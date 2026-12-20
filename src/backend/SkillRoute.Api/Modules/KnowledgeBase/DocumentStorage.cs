using System.Buffers;
using Microsoft.Extensions.Options;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal sealed class DocumentStorage(IOptions<KnowledgeOptions> options, IWebHostEnvironment environment)
{
    private readonly string root = ResolveRoot(options.Value, environment);

    internal async Task<long> StageAsync(Guid organizationId, Guid id, Stream source, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateDirectory(OrganizationPath(organizationId));
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Unexpected linked organization storage directory.");
        }

        await using var target = new FileStream(StagedPath(organizationId, id), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long size = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (read == 0) break;
                size += read;
                if (size > options.Value.MaxFileBytes) throw DocumentError.TooLarge();
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            if (size == 0) throw new DocumentError(400, "empty_file", "The uploaded file is empty.");
            return size;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    internal Stream OpenStaged(Guid organizationId, Guid id) =>
        new FileStream(StagedPath(organizationId, id), FileMode.Open, FileAccess.Read, FileShare.Read);

    internal void Publish(Guid organizationId, Guid id) => File.Move(StagedPath(organizationId, id), FilePath(organizationId, id));

    internal Stream OpenOriginal(Guid organizationId, Guid id) =>
        new FileStream(FilePath(organizationId, id), FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

    internal void DeleteStaged(Guid organizationId, Guid id) => File.Delete(StagedPath(organizationId, id));
    internal void DeleteOriginal(Guid organizationId, Guid id) => File.Delete(FilePath(organizationId, id));

    internal IEnumerable<(Guid OrganizationId, Guid Id, bool Staged)> FindOldFiles(DateTimeOffset threshold)
    {
        if (!Directory.Exists(root)) yield break;

        foreach (var directory in new DirectoryInfo(root).EnumerateDirectories())
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 ||
                !Guid.TryParseExact(directory.Name, "N", out var organizationId)) continue;

            foreach (var file in directory.EnumerateFiles())
            {
                if (file.LastWriteTimeUtc >= threshold || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                if (file.Extension is ".part" or ".original" &&
                    Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out var id))
                {
                    yield return (organizationId, id, file.Extension == ".part");
                }
            }
        }
    }

    private string OrganizationPath(Guid organizationId) => Path.Combine(root, organizationId.ToString("N"));
    private string FilePath(Guid organizationId, Guid id) => Path.Combine(OrganizationPath(organizationId), $"{id:N}.original");
    private string StagedPath(Guid organizationId, Guid id) => Path.Combine(OrganizationPath(organizationId), $"{id:N}.part");

    private static string ResolveRoot(KnowledgeOptions options, IWebHostEnvironment environment)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.StoragePath, environment.ContentRootPath));
        var web = Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"));
        var frontend = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "..", "frontend"));
        if (Within(path, web) || Within(path, frontend))
        {
            throw new InvalidOperationException("Knowledge Base storage must be outside public directories.");
        }

        return path;
    }

    private static bool Within(string path, string directory)
    {
        var relative = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}

internal sealed class DocumentError(int status, string code, string message) : Exception(message)
{
    internal int Status { get; } = status;
    internal string Code { get; } = code;
    internal static DocumentError TooLarge() => new(413, "file_too_large", "The file exceeds the upload limit.");
    internal static DocumentError Unsupported() => new(415, "unsupported_file_type", "Only PDF and DOCX are accepted.");
    internal static DocumentError Invalid() => new(422, "invalid_document", "The document is damaged or unreadable.");
    internal static DocumentError Limits() => new(422, "document_limits_exceeded", "The document exceeds processing limits.");
    internal static DocumentError Missing() => new(404, "not_found", "Document not found.");
}
