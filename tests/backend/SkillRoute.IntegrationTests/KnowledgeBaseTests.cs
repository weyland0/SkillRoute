using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.DependencyInjection;
using SkillRoute.Api.Modules.KnowledgeBase;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Word = DocumentFormat.OpenXml.Wordprocessing;

namespace SkillRoute.IntegrationTests;

[Collection("PostgreSQL schema")]
public sealed class KnowledgeBaseTests(PostgresApplication application) : IClassFixture<PostgresApplication>
{
    private const string Password = "Example!Pass1234";

    [PostgresFact]
    public async Task UploadDocxKeepsCyrillicTableOrderAndOriginalUntilDeletion()
    {
        using var manager = application.Browser();
        var organizationId = await RegisterAsync(manager);
        var original = Docx("Первая строка", "Последний абзац");
        using var upload = await UploadAsync(manager, original, "Материалы.docx");
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var metadata = await Json(upload);
        var id = metadata.GetProperty("id").GetGuid();
        Assert.Equal("Материалы.docx", metadata.GetProperty("fileName").GetString());
        Assert.Equal(original.Length, metadata.GetProperty("sizeBytes").GetInt64());
        Assert.False(metadata.TryGetProperty("storageKey", out _));
        Assert.True(File.Exists(Path.Combine(application.StoragePath, organizationId.ToString("N"), $"{id:N}.original")));
        var uri = "/api/documents/" + id;

        var detail = await manager.GetFromJsonAsync<JsonElement>(uri);
        Assert.Equal(id, detail.GetProperty("id").GetGuid());
        var preview = await manager.GetFromJsonAsync<JsonElement>(uri + "/preview");
        const string expected = "Первая строка\n\nТовар\tЦена\n\nПоследний абзац";
        Assert.Equal(expected, preview.GetProperty("text").GetString());
        Assert.Equal(expected.Length, preview.GetProperty("characterCount").GetInt32());
        using var download = await manager.GetAsync(uri + "/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("Материалы.docx", download.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal(original, await download.Content.ReadAsByteArrayAsync());

        await using var scope = application.Services.CreateAsyncScope();
        var sources = scope.ServiceProvider.GetRequiredService<ReadyKnowledgeSources>();
        var full = Assert.Single(await sources.ReadReadySourcesAsync(organizationId, [id], default));
        Assert.Equal(expected, full.ExtractedText);
        var foreign = await Assert.ThrowsAsync<DocumentError>(() => sources.ReadReadySourcesAsync(Guid.NewGuid(), [id], default));
        Assert.Equal(404, foreign.Status);

        using var removed = await DeleteAsync(manager, uri);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.False(File.Exists(Path.Combine(application.StoragePath, organizationId.ToString("N"), $"{id:N}.original")));
        using var repeat = await DeleteAsync(manager, uri);
        Assert.Equal(HttpStatusCode.NotFound, repeat.StatusCode);
    }

    [PostgresFact]
    public async Task PdfPagesAreExtractedAndPreviewIsLimited()
    {
        using var manager = application.Browser();
        await RegisterAsync(manager);
        using var upload = await UploadAsync(manager, Pdf("First page", "Second page " + new string('a', 100)), "manual.pdf");
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var id = (await Json(upload)).GetProperty("id").GetGuid();
        var preview = await manager.GetFromJsonAsync<JsonElement>("/api/documents/" + id + "/preview");
        Assert.StartsWith("First page\n\nSecond page ", preview.GetProperty("text").GetString());
        Assert.Equal(80, preview.GetProperty("text").GetString()!.Length);
        Assert.True(preview.GetProperty("truncated").GetBoolean());
        Assert.True(preview.GetProperty("characterCount").GetInt32() > 80);
    }

    [PostgresFact]
    public async Task InvalidAndOverLimitUploadsLeaveNoFilesOrRecords()
    {
        using var manager = application.Browser();
        var org = await RegisterAsync(manager);
        using var signatureMismatch = await UploadAsync(manager, Encoding.UTF8.GetBytes("wrong format"), "fake.pdf");
        await AssertProblem(signatureMismatch, HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        using var brokenPdf = await UploadAsync(manager, "%PDF-1.7\n"u8.ToArray(), "broken.pdf");
        await AssertProblem(brokenPdf, HttpStatusCode.UnprocessableEntity, "invalid_document");
        using var scanned = await UploadAsync(manager, Pdf((string?)null), "image-only.pdf");
        await AssertProblem(scanned, HttpStatusCode.UnprocessableEntity, "no_extractable_text");
        using var large = await UploadAsync(manager, new byte[4097], "large.docx");
        await AssertProblem(large, HttpStatusCode.RequestEntityTooLarge, "file_too_large");
        using var largeText = await UploadAsync(manager, Docx(new string('я', 8001)), "large-text.docx");
        await AssertProblem(largeText, HttpStatusCode.UnprocessableEntity, "document_limits_exceeded");
        using var largeArchive = await UploadAsync(manager, Docx(new string('я', 20_000)), "large-expanded.docx");
        await AssertProblem(largeArchive, HttpStatusCode.UnprocessableEntity, "document_limits_exceeded");
        using var notWord = await UploadAsync(manager, GenericZip(), "archive.docx");
        await AssertProblem(notWord, HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        var list = await manager.GetFromJsonAsync<JsonElement>("/api/documents");
        Assert.Empty(list.GetProperty("items").EnumerateArray());
        Assert.Empty(Directory.GetFiles(Path.Combine(application.StoragePath, org.ToString("N"))));
    }

    [PostgresFact]
    public async Task OrganizationScopeAndEmployeePermissionsApplyToAllDocumentEndpoints()
    {
        using var manager = application.Browser();
        await RegisterAsync(manager);
        using var upload = await UploadAsync(manager, Docx("Служебный текст"), "private.docx");
        var uri = "/api/documents/" + (await Json(upload)).GetProperty("id").GetGuid();
        using var foreign = application.Browser();
        await RegisterAsync(foreign);
        var otherList = await foreign.GetFromJsonAsync<JsonElement>("/api/documents");
        Assert.Empty(otherList.GetProperty("items").EnumerateArray());
        foreach (var address in new[] { uri, uri + "/preview", uri + "/download" })
        {
            using var forbidden = await foreign.GetAsync(address);
            Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        }
        using var otherDelete = await DeleteAsync(foreign, uri);
        Assert.Equal(HttpStatusCode.NotFound, otherDelete.StatusCode);

        var email = Guid.NewGuid().ToString("N") + "@example.test";
        using var created = await SendAsync(manager, HttpMethod.Post, "/api/employees",
            JsonContent.Create(new { firstName = "Test", lastName = "Employee", email }));
        var password = (await Json(created)).GetProperty("temporaryPassword").GetString();
        using var employee = application.Browser();
        using var signIn = await SendAsync(employee, HttpMethod.Post, "/api/auth/login", JsonContent.Create(new { email, password }));
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        using var changed = await SendAsync(employee, HttpMethod.Post, "/api/auth/change-password",
            JsonContent.Create(new { currentPassword = password, newPassword = "Different!Pass567" }));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var direct = await employee.GetAsync("/api/documents");
        Assert.Equal(HttpStatusCode.Forbidden, direct.StatusCode);
        using var create = await UploadAsync(employee, Docx("Attempt"), "employee.docx");
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        using var anonymous = application.Browser();
        using var unauthorized = await anonymous.GetAsync("/api/documents");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [PostgresFact]
    public async Task IdempotentRetriesPaginationAndConcurrentQuotaRemainConsistent()
    {
        using var manager = application.Browser();
        await RegisterAsync(manager);
        var bytes = Docx("Sample");
        var key = Guid.NewGuid();
        using var first = await UploadAsync(manager, bytes, "first.docx", key);
        using var replay = await UploadAsync(manager, bytes, "first.docx", key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var firstId = (await Json(first)).GetProperty("id").GetGuid();
        Assert.Equal(firstId, (await Json(replay)).GetProperty("id").GetGuid());
        using var mismatch = await UploadAsync(manager, bytes, "second.docx", key);
        await AssertProblem(mismatch, HttpStatusCode.Conflict, "idempotency_mismatch");
        var competing = await Task.WhenAll(UploadAsync(manager, bytes, "second.docx"), UploadAsync(manager, bytes, "third.docx"));
        using var accepted = Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Created);
        using var quota = Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblem(quota, HttpStatusCode.Conflict, "document_quota_exceeded");

        var firstPage = await manager.GetFromJsonAsync<JsonElement>("/api/documents?limit=1");
        var newest = Assert.Single(firstPage.GetProperty("items").EnumerateArray());
        Assert.NotEqual(firstId, newest.GetProperty("id").GetGuid());
        Assert.False(newest.TryGetProperty("text", out _));
        var next = firstPage.GetProperty("nextCursor").GetString();
        var lastPage = await manager.GetFromJsonAsync<JsonElement>("/api/documents?limit=1&cursor=" + next);
        Assert.Equal(firstId, Assert.Single(lastPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, lastPage.GetProperty("nextCursor").ValueKind);
    }

    [PostgresFact]
    public async Task DocumentMutationsRejectMissingCsrfBeforeReadingFiles()
    {
        using var manager = application.Browser();
        await RegisterAsync(manager);
        using var noToken = await manager.PostAsync("/api/documents", Multipart(Docx("Sample"), "no-csrf.docx"));
        await AssertProblem(noToken, HttpStatusCode.Forbidden, "csrf_invalid");
        using var delete = await manager.DeleteAsync("/api/documents/" + Guid.NewGuid());
        await AssertProblem(delete, HttpStatusCode.Forbidden, "csrf_invalid");
    }

    internal static async Task<Guid> RegisterAsync(HttpClient client)
    {
        var email = Guid.NewGuid().ToString("N") + "@example.test";
        using var register = await SendAsync(client, HttpMethod.Post, "/api/auth/register",
            JsonContent.Create(new { organizationName = "Knowledge test", firstName = "Test", lastName = "Manager", email, password = Password }));
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var organizationId = (await Json(register)).GetProperty("organizationId").GetGuid();
        using var login = await SendAsync(client, HttpMethod.Post, "/api/auth/login", JsonContent.Create(new { email, password = Password }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return organizationId;
    }

    internal static Task<HttpResponseMessage> UploadAsync(HttpClient manager, byte[] bytes, string name, Guid? key = null) =>
        SendAsync(manager, HttpMethod.Post, "/api/documents", Multipart(bytes, name), key);
    private static Task<HttpResponseMessage> DeleteAsync(HttpClient manager, string uri) =>
        SendAsync(manager, HttpMethod.Delete, uri);

    private static MultipartFormDataContent Multipart(byte[] bytes, string name)
    {
        var multipart = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        multipart.Add(content, "file", name);
        return multipart;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string uri,
        HttpContent? content = null, Guid? key = null)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf-token");
        using var request = new HttpRequestMessage(method, uri) { Content = content };
        request.Headers.Add("X-CSRF-Token", csrf.GetProperty("csrfToken").GetString());
        if (key.HasValue) request.Headers.Add("Idempotency-Key", key.Value.ToString());
        return await client.SendAsync(request);
    }

    private static async Task AssertProblem(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, (await Json(response)).GetProperty("code").GetString());
    }
    private static Task<JsonElement> Json(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();

    internal static byte[] Docx(string text, string? last = null)
    {
        using var bytes = new MemoryStream();
        using (var document = WordprocessingDocument.Create(bytes, WordprocessingDocumentType.Document))
        {
            var body = new Word.Body(Paragraph(text));
            if (last is not null)
            {
                body.Append(new Word.Table(new Word.TableRow(
                    new Word.TableCell(Paragraph("Товар")), new Word.TableCell(Paragraph("Цена")))), Paragraph(last));
            }
            document.AddMainDocumentPart().Document = new Word.Document(body);
        }
        return bytes.ToArray();
    }
    private static Word.Paragraph Paragraph(string text) => new(new Word.Run(new Word.Text(text)));

    private static byte[] Pdf(params string?[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var content in pages)
        {
            var page = builder.AddPage(595, 842);
            if (content is not null) page.AddText(content, 12, new PdfPoint(30, 750), font);
        }
        return builder.Build();
    }

    private static byte[] GenericZip()
    {
        using var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = archive.CreateEntry("hello.txt").Open())
            entry.Write("Hello"u8);
        return bytes.ToArray();
    }
}
