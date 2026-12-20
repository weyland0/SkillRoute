using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkillRoute.Api.Modules.LearningDesigner;
using static SkillRoute.IntegrationTests.KnowledgeBaseTests;

namespace SkillRoute.IntegrationTests;

[Collection("PostgreSQL schema")]
public sealed class LearningDesignerTests(PostgresApplication application) : IClassFixture<PostgresApplication>
{
    private const string SourceText = "Сначала менеджер выясняет задачу клиента. Подтверждённые характеристики продукта берутся из каталога компании.";

    [PostgresFact]
    public async Task GeneratesEditsAndPublishesWithSeparateLearnerAndAnswerViews()
    {
        using var manager = application.Browser();
        var organization = await RegisterAsync(manager);
        var source = await UploadSource(manager);
        using var generated = await Generate(manager, [source], key: Guid.NewGuid());
        var draft = await Success(generated, HttpStatusCode.Created);
        var programId = draft["id"]!.GetValue<Guid>();
        var uri = "/api/programs/" + programId;
        Assert.Equal("draft", draft["status"]!.GetValue<string>());
        Assert.Equal("fake", draft["generationModel"]!.GetValue<string>());
        var firstLesson = draft["lessons"]!.AsArray().Single()!;
        var question = firstLesson["questions"]!.AsArray().Single()!;
        Assert.Equal(0, question["correctOptionIndex"]!.GetValue<int>());

        var summary = await manager.GetFromJsonAsync<JsonObject>("/api/programs?status=draft");
        var row = Assert.Single(summary!["items"]!.AsArray());
        Assert.Equal(1, row!["lessonCount"]!.GetValue<int>());
        Assert.Null(row["lessons"]);
        using var loadedDraft = await manager.GetAsync(uri);
        Assert.Equal(HttpStatusCode.OK, loadedDraft.StatusCode);

        var editedTitle = "Уточнённая учебная программа";
        var edit = Editable(draft);
        edit["title"] = editedTitle;
        var editedQuestion = edit["lessons"]![0]!["questions"]![0]!;
        editedQuestion["correctOptionIndex"] = 1;
        editedQuestion["explanation"] = "Новая проверенная руководителем формулировка.";

        using var saved = await Write(manager, HttpMethod.Put, uri, edit, Revision(generated));
        var savedDraft = await Success(saved);
        Assert.Equal(editedTitle, savedDraft["title"]!.GetValue<string>());
        Assert.Equal(2, savedDraft["revision"]!.GetValue<int>());
        using var stale = await Write(manager, HttpMethod.Put, uri, edit, Revision(generated));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        using var noReview = await Write(manager, HttpMethod.Post, uri + "/publish", new { reviewConfirmed = false }, Revision(saved));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReview.StatusCode);
        using var published = await Write(manager, HttpMethod.Post, uri + "/publish", new { reviewConfirmed = true }, Revision(saved));
        Assert.Equal("published", (await Success(published))["status"]!.GetValue<string>());
        using var blockedEdit = await Write(manager, HttpMethod.Put, uri, edit, Revision(published));
        Assert.Equal(HttpStatusCode.Conflict, blockedEdit.StatusCode);
        using var blockedDelete = await Write(manager, HttpMethod.Delete, uri, revision: Revision(published));
        Assert.Equal(HttpStatusCode.Conflict, blockedDelete.StatusCode);

        using var deletedSource = await Write(manager, HttpMethod.Delete, "/api/documents/" + source);
        Assert.Equal(HttpStatusCode.NoContent, deletedSource.StatusCode);
        using var persisted = await manager.GetAsync(uri);
        var savedSources = (await Success(persisted))["sources"]!.AsArray();
        Assert.Equal(source, Assert.Single(savedSources)!["documentId"]!.GetValue<Guid>());

        await using var scope = application.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<PublishedCourseReader>();
        var course = await reader.ReadCourseAsync(organization, programId, default);
        Assert.NotNull(course);
        Assert.Equal(editedTitle, course.Title);
        var publishedQuestion = Assert.Single(Assert.Single(course.Lessons).Questions);
        var publicJson = JsonSerializer.Serialize(publishedQuestion, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("correctOptionIndex", publicJson);
        Assert.DoesNotContain("explanation", publicJson);
        var answer = Assert.Single(await reader.ReadAnswerKeyAsync(organization, programId, default));
        Assert.Equal(publishedQuestion.Id, answer.QuestionId);
        Assert.Equal(1, answer.CorrectOptionIndex);
        Assert.Null(await reader.ReadCourseAsync(Guid.NewGuid(), programId, default));
        Assert.Empty(await reader.ReadAnswerKeyAsync(Guid.NewGuid(), programId, default));
    }

    [PostgresFact]
    public async Task ForeignProgramsForeignSourcesAndEmployeeAreDenied()
    {
        using var first = application.Browser();
        using var second = application.Browser();
        await RegisterAsync(first);
        await RegisterAsync(second);
        var source = await UploadSource(first);
        using var deniedSource = await Generate(second, [source]);
        Assert.Equal(HttpStatusCode.NotFound, deniedSource.StatusCode);
        using var generated = await Generate(first, [source]);
        var program = await Success(generated, HttpStatusCode.Created);
        var uri = "/api/programs/" + program["id"]!.GetValue<Guid>();
        using var deniedGet = await second.GetAsync(uri);
        Assert.Equal(HttpStatusCode.NotFound, deniedGet.StatusCode);
        using var deniedEdit = await Write(second, HttpMethod.Put, uri, Editable(program), Revision(generated));
        Assert.Equal(HttpStatusCode.NotFound, deniedEdit.StatusCode);
        using var deniedPublish = await Write(second, HttpMethod.Post, uri + "/publish", new { reviewConfirmed = true }, Revision(generated));
        Assert.Equal(HttpStatusCode.NotFound, deniedPublish.StatusCode);
        using var deniedDelete = await Write(second, HttpMethod.Delete, uri, revision: Revision(generated));
        Assert.Equal(HttpStatusCode.NotFound, deniedDelete.StatusCode);

        var email = Guid.NewGuid().ToString("N") + "@example.test";
        using var created = await Write(first, HttpMethod.Post, "/api/employees", new { email, firstName = "Test", lastName = "Employee" });
        var temporary = (await Success(created, HttpStatusCode.Created))["temporaryPassword"]!.GetValue<string>();
        using var employee = application.Browser();
        using var login = await Write(employee, HttpMethod.Post, "/api/auth/login", new { email, password = temporary });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var change = await Write(employee, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = temporary, newPassword = "Example!Password945" });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        using var employeeGet = await employee.GetAsync(uri);
        Assert.Equal(HttpStatusCode.Forbidden, employeeGet.StatusCode);
        using var employeeGenerate = await Generate(employee, [source]);
        Assert.Equal(HttpStatusCode.Forbidden, employeeGenerate.StatusCode);
    }

    [PostgresFact]
    public async Task FailedGenerationLeavesNoDraftAndReplayReturnsOnlyOneProgram()
    {
        using var manager = application.Browser();
        await RegisterAsync(manager);
        var weak = await UploadSource(manager, "Мало текста.");
        using var failed = await Generate(manager, [weak]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, failed.StatusCode);
        using var empty = await manager.GetAsync("/api/programs");
        Assert.Empty((await Success(empty))["items"]!.AsArray());
        var source = await UploadSource(manager);
        var key = Guid.NewGuid();
        using var valid = await Generate(manager, [source], key);
        using var replay = await Generate(manager, [source], key);
        Assert.Equal((await Success(valid, HttpStatusCode.Created))["id"]!.GetValue<Guid>(),
            (await Success(replay, HttpStatusCode.Created))["id"]!.GetValue<Guid>());
        using var mismatch = await Generate(manager, [source], key, "Другой курс");
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        using var list = await manager.GetAsync("/api/programs");
        Assert.Single((await Success(list))["items"]!.AsArray());
    }

    [PostgresFact]
    public async Task DraftUpdatesAreAtomicAndRejectSubstitutedIdentities()
    {
        using var manager = application.Browser();
        await RegisterAsync(manager);
        var source = await UploadSource(manager);
        using var generated = await Generate(manager, [source]);
        var program = await Success(generated, HttpStatusCode.Created);
        var uri = "/api/programs/" + program["id"]!.GetValue<Guid>();

        var invalid = Editable(program);
        invalid["title"] = "Это изменение не должно сохраниться";
        invalid["lessons"]![0]!["questions"]![0]!["id"] = JsonValue.Create(Guid.NewGuid());
        using var foreignChild = await Write(manager, HttpMethod.Put, uri, invalid, Revision(generated));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, foreignChild.StatusCode);
        using var unchanged = await manager.GetAsync(uri);
        Assert.Equal(program["title"]!.GetValue<string>(), (await Success(unchanged))["title"]!.GetValue<string>());

        var append = Editable(program);
        var secondLesson = append["lessons"]![0]!.DeepClone();
        secondLesson["id"] = null;
        secondLesson["title"] = "Второй урок";
        secondLesson["questions"]![0]!["id"] = null;
        append["lessons"]!.AsArray().Insert(0, secondLesson);
        using var saved = await Write(manager, HttpMethod.Put, uri, append, Revision(unchanged));
        var savedProgram = await Success(saved);
        var lessons = savedProgram["lessons"]!.AsArray();
        Assert.Equal(2, lessons.Count);
        Assert.Equal("Второй урок", lessons[0]!["title"]!.GetValue<string>());
        Assert.NotEqual(lessons[0]!["id"]!.GetValue<Guid>(), lessons[1]!["id"]!.GetValue<Guid>());

        var remove = Editable(savedProgram);
        remove["lessons"]!.AsArray().RemoveAt(0);
        using var savedAgain = await Write(manager, HttpMethod.Put, uri, remove, Revision(saved));
        Assert.Single((await Success(savedAgain))["lessons"]!.AsArray());
        using var deleted = await Write(manager, HttpMethod.Delete, uri, revision: Revision(savedAgain));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await manager.GetAsync(uri);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [PostgresFact]
    public async Task PublicationRevalidatesPersistedQuestions()
    {
        using var manager = application.Browser();
        await RegisterAsync(manager);
        var source = await UploadSource(manager);
        using var generated = await Generate(manager, [source]);
        var draft = await Success(generated, HttpStatusCode.Created);
        var id = draft["id"]!.GetValue<Guid>();
        var lessonId = draft["lessons"]![0]!["id"]!.GetValue<Guid>();
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDesignerDbContext>();
            await db.Set<LearningQuestion>().Where(question => question.LessonId == lessonId).ExecuteDeleteAsync();
        }
        using var rejected = await Write(manager, HttpMethod.Post, $"/api/programs/{id}/publish",
            new { reviewConfirmed = true }, Revision(generated));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        using var unchanged = await manager.GetAsync($"/api/programs/{id}");
        Assert.Equal("draft", (await Success(unchanged))["status"]!.GetValue<string>());
    }

    [PostgresFact]
    public async Task DatabaseRollsBackProgramIfAnInvalidQuestionBreaksTheAtomicWrite()
    {
        using var manager = application.Browser();
        var organization = await RegisterAsync(manager);
        var profile = await manager.GetFromJsonAsync<JsonObject>("/api/auth/me");
        var author = profile!["id"]!.GetValue<Guid>();
        var id = Guid.NewGuid();
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDesignerDbContext>();
            var program = new LearningProgram
            {
                Id = id, OrganizationId = organization, CreatedByUserId = author, Title = "Atomic test",
                Description = "A program created only in the test database.", GenerationModel = "fake",
                CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            var lesson = new LearningLesson { Id = Guid.NewGuid(), SortOrder = 1, Title = "Test", Content = "Test" };
            lesson.Questions.Add(new LearningQuestion
            {
                Id = Guid.NewGuid(), SortOrder = 1, Text = "Synthetic question", Options = ["one", "two"],
                CorrectOptionIndex = 99, Explanation = "Invalid test answer."
            });
            program.Lessons.Add(lesson);
            db.Programs.Add(program);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        using var missing = await manager.GetAsync("/api/programs/" + id);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private static JsonNode Editable(JsonNode program) => new JsonObject
    {
        ["title"] = program["title"]!.DeepClone(), ["description"] = program["description"]!.DeepClone(),
        ["learningObjectives"] = program["learningObjectives"]!.DeepClone(), ["lessons"] = program["lessons"]!.DeepClone()
    };

    private static string Revision(HttpResponseMessage response) => response.Headers.ETag!.Tag;

    private static async Task<Guid> UploadSource(HttpClient manager, string content = SourceText)
    {
        using var uploaded = await UploadAsync(manager, Docx(content), "source.docx");
        return (await Success(uploaded, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
    }

    private static Task<HttpResponseMessage> Generate(HttpClient manager, Guid[] sources,
        Guid? key = null, string title = "Курс продаж") =>
        Write(manager, HttpMethod.Post, "/api/programs/generate", new { title, sourceDocumentIds = sources }, key: key);

    private static async Task<HttpResponseMessage> Write(HttpClient browser, HttpMethod method, string uri, object? body = null,
        string? revision = null, Guid? key = null)
    {
        var csrf = await browser.GetFromJsonAsync<JsonElement>("/api/auth/csrf-token");
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("X-CSRF-Token", csrf.GetProperty("csrfToken").GetString());
        if (revision is not null) request.Headers.Add("If-Match", revision);
        if (key is { } value) request.Headers.Add("Idempotency-Key", value.ToString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return await browser.SendAsync(request);
    }

    private static async Task<JsonNode> Success(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }
}
