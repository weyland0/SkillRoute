using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using SkillRoute.Api.Http;
using SkillRoute.Api.Modules.IdentityAndOrganizations;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal static class KnowledgeEndpoints
{
    private sealed record UploadForm(IFormFile File);

    internal static void MapKnowledgeBase(this WebApplication app)
    {
        var documents = app.MapGroup("/api/documents").WithTags("Knowledge Base")
            .RequireAuthorization(IdentityModule.ManagerAccess)
            .AddEndpointFilter<ValidateAntiforgery>()
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (DocumentError error) { return ApiProblems.Error(error.Status, error.Code, error.Message); }
            });

        documents.MapPost("", Upload).WithName("UploadDocument")
            .Accepts<UploadForm>("multipart/form-data").Produces<DocumentView>(201)
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(409)
            .ProducesProblem(413).ProducesProblem(415).ProducesProblem(422).ProducesProblem(429).ProducesProblem(500);
        documents.MapGet("", (int? limit, string? cursor, AuthenticatedUser account, KnowledgeDocuments service,
            CancellationToken token) => service.ListAsync(account.Require().OrganizationId, limit ?? 20, cursor, token))
            .WithName("ListDocuments").Produces<DocumentPage>().ProducesProblem(400).ProducesProblem(401).ProducesProblem(403);
        documents.MapGet("/{id:guid}", (Guid id, AuthenticatedUser account, KnowledgeDocuments service, CancellationToken token) =>
                service.GetAsync(account.Require().OrganizationId, id, token))
            .WithName("GetDocument").Produces<DocumentView>().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        documents.MapGet("/{id:guid}/preview",
            (Guid id, AuthenticatedUser account, KnowledgeDocuments service, CancellationToken token) =>
                service.PreviewAsync(account.Require().OrganizationId, id, token))
            .WithName("PreviewDocument").Produces<DocumentPreview>().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        documents.MapGet("/{id:guid}/download", Download)
            .WithName("DownloadDocument").Produces(200, contentType: "application/pdf",
                additionalContentTypes: ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"])
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(500);
        documents.MapDelete("/{id:guid}",
                async (Guid id, AuthenticatedUser account, KnowledgeDocuments service, CancellationToken token) =>
                {
                    await service.DeleteAsync(account.Require().OrganizationId, id, token);
                    return TypedResults.NoContent();
                })
            .WithName("DeleteDocument").Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(500);
    }

    private static async Task<IResult> Upload(HttpContext context, AuthenticatedUser account, KnowledgeDocuments service,
        IOptions<KnowledgeOptions> options, CancellationToken token)
    {
        if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var type) ||
            !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            throw new DocumentError(415, "invalid_multipart", "Send the file as multipart/form-data.");
        }

        var boundary = HeaderUtilities.RemoveQuotes(type.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 70)
        {
            throw InvalidMultipart();
        }

        var maxRequestBytes = options.Value.MaxFileBytes + 64 * 1024L;
        if (context.Request.ContentLength > maxRequestBytes) throw DocumentError.TooLarge();
        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = maxRequestBytes;

        Guid? uploadKey = null;
        if (context.Request.Headers.TryGetValue("Idempotency-Key", out var key))
        {
            if (key.Count != 1 || !Guid.TryParse(key[0], out var parsed) || parsed == Guid.Empty)
            {
                throw new DocumentError(400, "invalid_request", "Idempotency-Key must be a non-empty UUID.");
            }
            uploadKey = parsed;
        }

        var body = new MultipartReader(boundary, context.Request.Body) { HeadersCountLimit = 8, HeadersLengthLimit = 4096 };
        MultipartSection section;
        try { section = await body.ReadNextSectionAsync(token) ?? throw InvalidMultipart(); }
        catch (InvalidDataException) { throw InvalidMultipart(); }
        catch (BadHttpRequestException exception) when (exception.StatusCode == 413) { throw DocumentError.TooLarge(); }

        if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) ||
            !disposition.IsFileDisposition() ||
            !HeaderUtilities.RemoveQuotes(disposition.Name).Equals("file", StringComparison.Ordinal))
        {
            throw InvalidMultipart();
        }

        var fileName = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue
            ? disposition.FileNameStar : disposition.FileName).Value ?? throw InvalidMultipart();
        var user = account.Require();
        var document = await service.UploadAsync(user.OrganizationId, user.Id, uploadKey, fileName, section.Body,
            async cancellationToken =>
            {
                if (await body.ReadNextSectionAsync(cancellationToken) is not null) throw InvalidMultipart();
            }, token);
        return TypedResults.Created($"/api/documents/{document.Id}", document);
    }

    private static async Task<IResult> Download(Guid id, HttpContext context, AuthenticatedUser account,
        KnowledgeDocuments service, CancellationToken token)
    {
        var (document, stream) = await service.DownloadAsync(account.Require().OrganizationId, id, token);
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.File(stream, document.MediaType, document.FileName);
    }

    private static DocumentError InvalidMultipart() =>
        new(400, "invalid_multipart", "Send one file in the multipart field named file.");
}
