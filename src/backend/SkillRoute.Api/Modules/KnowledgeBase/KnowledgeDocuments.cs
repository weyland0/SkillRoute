using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal sealed record DocumentView(Guid Id, string FileName, string FileExtension, string MediaType,
    long SizeBytes, DocumentStatus Status, DateTimeOffset CreatedAt, DateTimeOffset ProcessedAt)
{
    internal static DocumentView From(KnowledgeDocument document) => new(document.Id, document.FileName,
        document.FileExtension, document.MediaType, document.SizeBytes, document.Status, document.CreatedAt, document.ProcessedAt);
}

internal sealed record DocumentPage(IReadOnlyList<DocumentView> Items, string? NextCursor);
internal sealed record DocumentPreview(Guid DocumentId, string Text, int CharacterCount, bool Truncated);

internal sealed class KnowledgeDocuments(KnowledgeDbContext db, DocumentStorage storage, DocumentExtraction extractor,
    IOptions<KnowledgeOptions> options, TimeProvider time,
    [FromKeyedServices(KnowledgeModule.UploadSlots)] SemaphoreSlim uploadSlots, ILogger<KnowledgeDocuments> logger)
{
    internal async Task<DocumentView> UploadAsync(Guid organizationId, Guid uploaderId, Guid? uploadKey,
        string submittedName, Stream source, Func<CancellationToken, Task> validateEnd, CancellationToken cancellationToken)
    {
        var (fileName, extension, mediaType) = ValidateName(submittedName);
        if (!await uploadSlots.WaitAsync(0, cancellationToken))
        {
            throw new DocumentError(429, "upload_busy", "Too many documents are being processed. Try again shortly.");
        }

        var id = Guid.NewGuid();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(options.Value.MaxProcessingSeconds));
        var token = deadline.Token;
        var published = false;
        var committing = false;
        try
        {
            var size = await storage.StageAsync(organizationId, id, source, token);
            await validateEnd(token);
            string text;
            string? fingerprint = null;
            await using (var staged = storage.OpenStaged(organizationId, id))
            {
                if (uploadKey.HasValue)
                {
                    fingerprint = Convert.ToHexString(await SHA256.HashDataAsync(staged, token));
                    staged.Position = 0;
                    var replay = await FindReplayAsync(organizationId, uploaderId, uploadKey.Value, fileName, fingerprint, token);
                    if (replay is not null) return DocumentView.From(replay);
                }

                text = await extractor.ExtractAsync(staged, extension, token);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await LockOrganizationAsync(organizationId, token);
            if (uploadKey.HasValue)
            {
                var replay = await FindReplayAsync(organizationId, uploaderId, uploadKey.Value, fileName, fingerprint!, token);
                if (replay is not null) return DocumentView.From(replay);
            }

            if (await db.Documents.CountAsync(document => document.OrganizationId == organizationId, token) >=
                options.Value.MaxDocumentsPerOrganization)
            {
                throw new DocumentError(409, "document_quota_exceeded", "This organization has reached its document limit.");
            }

            var timestamp = time.GetUtcNow();
            var document = new KnowledgeDocument
            {
                Id = id,
                OrganizationId = organizationId,
                UploadedByUserId = uploaderId,
                FileName = fileName,
                FileExtension = extension,
                MediaType = mediaType,
                SizeBytes = size,
                UploadKey = uploadKey,
                UploadFingerprint = fingerprint,
                CreatedAt = timestamp,
                ProcessedAt = timestamp,
                Status = DocumentStatus.Ready,
                Text = new KnowledgeDocumentText
                {
                    OrganizationId = organizationId,
                    DocumentId = id,
                    ExtractedText = text,
                    CharacterCount = text.Length
                }
            };
            storage.Publish(organizationId, id);
            published = true;
            db.Documents.Add(document);
            await db.SaveChangesAsync(token);
            // Once commit has started, an interrupted response cannot tell us whether PostgreSQL committed.
            committing = true;
            await transaction.CommitAsync(token);
            return DocumentView.From(document);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DocumentError(422, "processing_timeout", "The document took too long to process.");
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == 413)
        {
            throw DocumentError.TooLarge();
        }
        catch (InvalidDataException)
        {
            throw new DocumentError(400, "invalid_multipart", "Send one file in a valid multipart request.");
        }
        catch (IOException)
        {
            throw new DocumentError(500, "storage_unavailable", "The document could not be stored.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new DocumentError(500, "storage_unavailable", "The document could not be stored.");
        }
        finally
        {
            try
            {
                BestEffortCleanup(organizationId, id, staged: true);
                if (published && !committing) BestEffortCleanup(organizationId, id, staged: false);
            }
            finally
            {
                uploadSlots.Release();
            }
        }
    }

    internal async Task<DocumentPage> ListAsync(Guid organizationId, int limit, string? cursor, CancellationToken token)
    {
        if (limit is < 1 or > 100)
        {
            throw new DocumentError(400, "invalid_request", "Limit must be between 1 and 100.");
        }

        var query = Ready(organizationId);
        if (cursor is not null)
        {
            var after = ReadCursor(organizationId, cursor);
            query = query.Where(document => document.CreatedAt < after.CreatedAt ||
                document.CreatedAt == after.CreatedAt && document.Id.CompareTo(after.Id) < 0);
        }

        var page = await query.OrderByDescending(document => document.CreatedAt).ThenByDescending(document => document.Id)
            .Take(limit + 1).ToListAsync(token);
        var cursorNext = page.Count > limit
            ? WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(
                new DocumentCursor(organizationId, page[limit - 1].CreatedAt, page[limit - 1].Id)))
            : null;
        return new DocumentPage(page.Take(limit).Select(DocumentView.From).ToArray(), cursorNext);
    }

    internal async Task<DocumentView> GetAsync(Guid organizationId, Guid id, CancellationToken token) =>
        DocumentView.From(await Ready(organizationId).SingleOrDefaultAsync(document => document.Id == id, token)
            ?? throw DocumentError.Missing());

    internal async Task<DocumentPreview> PreviewAsync(Guid organizationId, Guid id, CancellationToken token)
    {
        var length = options.Value.PreviewCharacters;
        var row = await Ready(organizationId).Where(document => document.Id == id)
            .Select(document => new
            {
                Text = document.Text!.ExtractedText.Substring(0, length),
                Count = document.Text.CharacterCount
            }).SingleOrDefaultAsync(token) ?? throw DocumentError.Missing();

        var text = row.Text;
        if (text.Length > length)
        {
            var end = char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
            text = text[..end];
        }
        return new DocumentPreview(id, text, row.Count, row.Count > text.Length);
    }

    internal async Task<(DocumentView Document, Stream Original)> DownloadAsync(Guid organizationId, Guid id, CancellationToken token)
    {
        var document = await GetAsync(organizationId, id, token);
        try
        {
            return (document, storage.OpenOriginal(organizationId, id));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!await Ready(organizationId).AnyAsync(row => row.Id == id, token)) throw DocumentError.Missing();
            logger.LogWarning("Original unavailable for document {DocumentId}", id);
            throw new DocumentError(500, "storage_unavailable", "The original document is unavailable.");
        }
    }

    internal async Task DeleteAsync(Guid organizationId, Guid id, CancellationToken token)
    {
        var updated = await db.Documents.Where(document => document.OrganizationId == organizationId && document.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(document => document.Status, DocumentStatus.Deleting), token);
        if (updated == 0) throw DocumentError.Missing();

        try
        {
            await FinishDeleteAsync(organizationId, id, token);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Deletion will be retried for document {DocumentId}", id);
            throw new DocumentError(500, "deletion_pending", "The document is unavailable and deletion will be retried.");
        }
    }

    internal async Task FinishDeleteAsync(Guid organizationId, Guid id, CancellationToken token)
    {
        try { storage.DeleteOriginal(organizationId, id); }
        catch (DirectoryNotFoundException) { }
        await db.Documents.Where(document => document.OrganizationId == organizationId && document.Id == id &&
                document.Status == DocumentStatus.Deleting).ExecuteDeleteAsync(token);
    }

    internal async Task RemoveOrphanAsync(Guid organizationId, Guid id, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await LockOrganizationAsync(organizationId, token);
        if (!await db.Documents.AnyAsync(document => document.OrganizationId == organizationId && document.Id == id, token))
        {
            storage.DeleteOriginal(organizationId, id);
        }
        await transaction.CommitAsync(token);
    }

    private IQueryable<KnowledgeDocument> Ready(Guid organizationId) => db.Documents.AsNoTracking()
        .Where(document => document.OrganizationId == organizationId && document.Status == DocumentStatus.Ready);

    private Task LockOrganizationAsync(Guid organizationId, CancellationToken token)
    {
        var bytes = organizationId.ToByteArray();
        var first = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        var second = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
        return db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({first}, {second})", token);
    }

    private async Task<KnowledgeDocument?> FindReplayAsync(Guid organizationId, Guid uploaderId, Guid uploadKey,
        string fileName, string fingerprint, CancellationToken token)
    {
        var original = await db.Documents.AsNoTracking().SingleOrDefaultAsync(document =>
            document.OrganizationId == organizationId && document.UploadedByUserId == uploaderId &&
            document.UploadKey == uploadKey, token);
        if (original is null) return null;
        if (original.Status != DocumentStatus.Ready || original.UploadFingerprint != fingerprint || original.FileName != fileName)
        {
            throw new DocumentError(409, "idempotency_mismatch", "The upload key was already used for a different request.");
        }
        return original;
    }

    private static (string Name, string Extension, string MediaType) ValidateName(string submitted)
    {
        var name = submitted.Split('/', '\\')[^1].Trim();
        if (name.Length is < 1 or > 180 || name.Any(char.IsControl))
        {
            throw new DocumentError(400, "invalid_file_name", "Provide a file name up to 180 characters.");
        }

        var extension = Path.GetExtension(name).ToLowerInvariant();
        var type = extension switch
        {
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => throw DocumentError.Unsupported()
        };
        return (name, extension, type);
    }

    private static DocumentCursor ReadCursor(Guid organizationId, string cursor)
    {
        if (cursor.Length > 512) throw InvalidCursor();
        try
        {
            var value = JsonSerializer.Deserialize<DocumentCursor>(WebEncoders.Base64UrlDecode(cursor));
            if (value is not null && value.OrganizationId == organizationId && value.Id != Guid.Empty &&
                value.CreatedAt != default && value.CreatedAt.Offset == TimeSpan.Zero) return value;
        }
        catch (Exception exception) when (exception is FormatException or JsonException or ArgumentException) { }
        throw InvalidCursor();
    }

    private static DocumentError InvalidCursor() => new(400, "invalid_cursor", "Invalid document cursor.");

    private void BestEffortCleanup(Guid organizationId, Guid id, bool staged)
    {
        try
        {
            if (staged) storage.DeleteStaged(organizationId, id);
            else storage.DeleteOriginal(organizationId, id);
        }
        catch (DirectoryNotFoundException) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("File cleanup will be retried for document {DocumentId}", id);
        }
    }

    private sealed record DocumentCursor(Guid OrganizationId, DateTimeOffset CreatedAt, Guid Id);
}
