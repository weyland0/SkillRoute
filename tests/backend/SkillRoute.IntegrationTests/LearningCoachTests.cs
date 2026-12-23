using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkillRoute.Api.Modules.LearningDesigner;
using SkillRoute.Api.Modules.LearningAndAssessment;
namespace SkillRoute.IntegrationTests;

[Collection("PostgreSQL schema")]
public sealed class LearningCoachTests(PostgresApplication application) : IClassFixture<PostgresApplication>
{
    private const string Password = "Example!Password945";
    internal static async Task<JsonNode> Ok(HttpResponseMessage r, HttpStatusCode code = HttpStatusCode.OK)
    { Assert.Equal(code, r.StatusCode); return (await r.Content.ReadFromJsonAsync<JsonNode>())!; }
    internal static async Task<HttpResponseMessage> Write(HttpClient c, string url, object body)
    {
        var csrf = await c.GetFromJsonAsync<JsonNode>("/api/auth/csrf-token");
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", csrf!["csrfToken"]!.GetValue<string>());
        return await c.SendAsync(request);
    }
    internal static async Task<(Guid Org, Guid User)> Register(HttpClient c)
    {
        var email = Guid.NewGuid().ToString("N") + "@example.test";
        await Ok(await Write(c, "/api/auth/register", new { organizationName = "Coach tests", firstName = "Test", lastName = "Manager", email, password = Password }), HttpStatusCode.Created);
        await Ok(await Write(c, "/api/auth/login", new { email, password = Password }));
        var p = await c.GetFromJsonAsync<JsonNode>("/api/auth/me"); return (p!["organizationId"]!.GetValue<Guid>(), p["id"]!.GetValue<Guid>());
    }
    internal async Task<(HttpClient Client, Guid Id)> Employee(HttpClient manager)
    {
        var email = Guid.NewGuid().ToString("N") + "@example.test";
        var created = await Ok(await Write(manager, "/api/employees", new { email, firstName = "Test", lastName = "Employee" }), HttpStatusCode.Created);
        var c = application.Browser(); var temp = created["temporaryPassword"]!.GetValue<string>();
        await Ok(await Write(c, "/api/auth/login", new { email, password = temp }));
        await Ok(await Write(c, "/api/auth/change-password", new { currentPassword = temp, newPassword = Password }));
        return (c, created["employee"]!["id"]!.GetValue<Guid>());
    }
    internal async Task<LearningProgram> Program(Guid org, Guid user, bool published = true)
    {
        var p = new LearningProgram
        {
            Id = Guid.NewGuid(),
            OrganizationId = org,
            CreatedByUserId = user,
            Title = "Coach test",
            Description = "Учебная программа",
            GenerationModel = "fake",
            Status = published ? ProgramStatus.Published : ProgramStatus.Draft,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            PublishedAtUtc = published ? DateTimeOffset.UtcNow : null,
            ReviewedByUserId = published ? user : null
        };
        for (var i = 1; i <= 2; i++)
        {
            var l = new LearningLesson { Id = Guid.NewGuid(), SortOrder = i, Title = "Урок " + i, Content = "Учебный материал" };
            for (var j = 1; j <= 3; j++) l.Questions.Add(new LearningQuestion { Id = Guid.NewGuid(), SortOrder = j, Text = "Вопрос " + j, Options = ["Верно", "Неверно"], CorrectOptionIndex = 0, Explanation = "Объяснение ответа" });
            p.Lessons.Add(l);
        }
        await using var scope = application.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<LearningDesignerDbContext>(); db.Programs.Add(p); await db.SaveChangesAsync(); return p;
    }
    internal static object Submission(LearningProgram p, Guid? lesson = null, int option = 0, Guid? key = null) => new { attemptId = key ?? Guid.NewGuid(), answers = (lesson is null ? p.Lessons.Select(l => l.Questions[0]) : p.Lessons.Single(l => l.Id == lesson).Questions).Select(q => new { questionId = q.Id, selectedOptionIndex = option }).ToArray() };
    internal static async Task<Guid> Assign(HttpClient manager, LearningProgram p, Guid employee)
    { var a = await Ok(await Write(manager, "/api/learning-assignments", new { learningProgramId = p.Id, employeeIds = new[] { employee } }), HttpStatusCode.Created); return a[0]!["id"]!.GetValue<Guid>(); }

    [PostgresFact]
    public async Task AssignmentsAreAtomicPublishedOnlyAndOrganizationScoped()
    {
        using var m = application.Browser(); var (org, user) = await Register(m); var (e, id) = await Employee(m); using var employee = e;
        using var other = application.Browser(); var (org2, user2) = await Register(other); var (e2, id2) = await Employee(other); using var foreign = e2;
        var p = await Program(org, user); var draft = await Program(org, user, false); var p2 = await Program(org2, user2);
        foreach (var input in new[] { new { learningProgramId = draft.Id, employeeIds = new[] { id } }, new { learningProgramId = p2.Id, employeeIds = new[] { id } }, new { learningProgramId = p.Id, employeeIds = new[] { id, id2 } } })
            Assert.Equal(HttpStatusCode.NotFound, (await Write(m, "/api/learning-assignments", input)).StatusCode);
        Assert.Empty((await m.GetFromJsonAsync<JsonNode>("/api/learning-assignments"))!["items"]!.AsArray());
        var a = await Assign(m, p, id);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(m, "/api/learning-assignments", new { learningProgramId = p.Id, employeeIds = new[] { id } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(employee, "/api/learning-assignments", new { learningProgramId = p.Id, employeeIds = new[] { id } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/learning-assignments/{a}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await foreign.GetAsync($"/api/my-learning/{a}")).StatusCode);
        Assert.Single((await employee.GetFromJsonAsync<JsonNode>("/api/my-learning"))!["items"]!.AsArray());
        Assert.Empty((await foreign.GetFromJsonAsync<JsonNode>("/api/my-learning"))!["items"]!.AsArray());
    }
    [PostgresFact]
    public async Task DiagnosticIsStablePrivateValidatedAndOnlyCompletedOnce()
    {
        using var m = application.Browser(); var (org, user) = await Register(m); var (e, id) = await Employee(m); using var employee = e;
        var p = await Program(org, user); var a = await Assign(m, p, id); var url = $"/api/my-learning/{a}";
        var q = await employee.GetStringAsync(url + "/diagnostic"); Assert.DoesNotContain("correctOptionIndex", q); Assert.DoesNotContain("explanation", q); Assert.Equal(q, await employee.GetStringAsync(url + "/diagnostic"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await employee.GetAsync(url + $"/lessons/{p.Lessons[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(employee, url + "/diagnostic/submit", new { attemptId = Guid.NewGuid(), answers = new[] { new { questionId = Guid.NewGuid(), selectedOptionIndex = 0 } } })).StatusCode);
        var body = Submission(p, option: 1); var result = await Ok(await Write(employee, url + "/diagnostic/submit", body));
        Assert.Equal(0, result["diagnosticScorePercent"]!.GetValue<decimal>()); Assert.Equal(0, result["progressPercent"]!.GetValue<decimal>());
        Assert.DoesNotContain("correctOptionIndex", result.ToJsonString()); Assert.DoesNotContain("explanation", result.ToJsonString());
        await Ok(await Write(employee, url + "/diagnostic/submit", body));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(employee, url + "/diagnostic/submit", Submission(p))).StatusCode);
        var recommendations = (await employee.GetFromJsonAsync<JsonNode>(url + "/recommendations"))!.AsArray(); Assert.Equal(2, recommendations.Count); Assert.All(recommendations, r => Assert.True(r!["priority"]!.GetValue<bool>()));
    }
    [PostgresFact]
    public async Task LearningFlowPersistsHistoryBestScoreAndCompletionAfterEveryLesson()
    {
        using var m = application.Browser(); var (org, user) = await Register(m); var (e, id) = await Employee(m); using var employee = e;
        var p = await Program(org, user); var a = await Assign(m, p, id); var url = $"/api/my-learning/{a}";
        await Ok(await Write(employee, url + "/diagnostic/submit", Submission(p)));
        foreach (var l in p.Lessons)
        {
            var lu = url + $"/lessons/{l.Id}";
            Assert.Contains("Учебный материал", (await employee.GetFromJsonAsync<JsonNode>(lu))!["content"]!.GetValue<string>());
            var q = await employee.GetStringAsync(lu + "/quiz"); Assert.DoesNotContain("correctOptionIndex", q); Assert.DoesNotContain("explanation", q);
            var failed = await Ok(await Write(employee, lu + "/attempts", Submission(p, l.Id, 1))); Assert.False(failed["attempts"]!.AsArray().Last()!["isPassed"]!.GetValue<bool>());
            var body = Submission(p, l.Id); var passed = await Ok(await Write(employee, lu + "/attempts", body));
            Assert.True(passed["attempts"]!.AsArray().Last()!["isPassed"]!.GetValue<bool>());
            await Ok(await Write(employee, lu + "/attempts", body));
        }
        var progress = await employee.GetFromJsonAsync<JsonNode>(url + "/progress"); Assert.Equal("completed", progress!["status"]!.GetValue<string>()); Assert.Equal(100, progress["progressPercent"]!.GetValue<decimal>()); Assert.NotNull(progress["completedAtUtc"]); Assert.Equal(4, progress["attempts"]!.AsArray().Count);
        var manager = await m.GetFromJsonAsync<JsonNode>($"/api/learning-assignments/{a}"); Assert.Equal(100, manager!["progressPercent"]!.GetValue<decimal>());
        await using var scope = application.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
        Assert.Equal(5, await db.Attempts.CountAsync(x => x.AssignmentId == a)); Assert.NotNull((await db.Assignments.SingleAsync(x => x.Id == a)).CompletedAtUtc);
    }
    [PostgresFact]
    public async Task ConcurrentDuplicateSubmissionConsumesOneAttemptAndThreeFailuresBlockFurtherAttempts()
    {
        using var m = application.Browser(); var (org, user) = await Register(m); var (e, id) = await Employee(m); using var employee = e;
        var p = await Program(org, user); var a = await Assign(m, p, id); var url = $"/api/my-learning/{a}";
        await Ok(await Write(employee, url + "/diagnostic/submit", Submission(p)));
        var path = url + $"/lessons/{p.Lessons[0].Id}/attempts"; var body = Submission(p, p.Lessons[0].Id, 1);
        // Pre-fetch CSRF to keep concurrency focused on submission.
        var csrf = (await employee.GetFromJsonAsync<JsonNode>("/api/auth/csrf-token"))!["csrfToken"]!.GetValue<string>();
        async Task<HttpResponseMessage> Send() { var r = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) }; r.Headers.Add("X-CSRF-Token", csrf); return await employee.SendAsync(r); }
        foreach (var r in await Task.WhenAll(Send(), Send())) await Ok(r);
        for (var i = 0; i < 2; i++) await Ok(await Write(employee, path, Submission(p, p.Lessons[0].Id, 1)));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(employee, path, Submission(p, p.Lessons[0].Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await employee.GetAsync(url + $"/lessons/{Guid.NewGuid()}/quiz")).StatusCode);
        var progress = await employee.GetFromJsonAsync<JsonNode>(url); Assert.Equal(3, progress!["attempts"]!.AsArray().Count); Assert.Null(progress["completedAtUtc"]);
    }
    [PostgresFact]
    public async Task EveryEmployeeResourceChecksOwnerAndRoleAndWritesRequireCsrf()
    {
        using var m = application.Browser(); var (org, user) = await Register(m);
        var (e, id) = await Employee(m); using var owner = e; var (e2, _) = await Employee(m); using var colleague = e2;
        using var foreignManager = application.Browser(); await Register(foreignManager);
        var p = await Program(org, user); var a = await Assign(m, p, id); var url = $"/api/my-learning/{a}"; var lesson = p.Lessons[0].Id;
        foreach (var suffix in new[] { "", "/progress", "/recommendations", "/diagnostic", $"/lessons/{lesson}", $"/lessons/{lesson}/quiz" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await colleague.GetAsync(url + suffix)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await m.GetAsync(url + suffix)).StatusCode);
        }
        foreach (var suffix in new[] { "/diagnostic/submit", $"/lessons/{lesson}/attempts" })
            Assert.Equal(HttpStatusCode.NotFound, (await Write(colleague, url + suffix, Submission(p))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/learning-assignments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(url + "/diagnostic/submit", Submission(p))).StatusCode);
        using var anonymous = application.Browser(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
    }
    [PostgresFact]
    public async Task InvalidQuestionsAndChangedReplayDoNotAlterProgressAndLoginRestoresResults()
    {
        using var m = application.Browser(); var (org, user) = await Register(m); var (e, id) = await Employee(m); using var employee = e;
        var p = await Program(org, user); var a = await Assign(m, p, id); var url = $"/api/my-learning/{a}";
        var key = Guid.NewGuid(); await Ok(await Write(employee, url + "/diagnostic/submit", Submission(p, key: key)));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(employee, url + "/diagnostic/submit", Submission(p, option: 1, key: key))).StatusCode);
        var lesson = p.Lessons[0]; var path = url + $"/lessons/{lesson.Id}/attempts";
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(employee, path, Submission(p, p.Lessons[1].Id))).StatusCode);
        await Ok(await Write(employee, path, Submission(p, lesson.Id, 1)));
        await Ok(await Write(employee, path, Submission(p, lesson.Id)));
        var profile = await employee.GetFromJsonAsync<JsonNode>("/api/auth/me");
        using var fresh = application.Browser(); await Ok(await Write(fresh, "/api/auth/login", new { email = profile!["email"]!.GetValue<string>(), password = Password }));
        var result = await fresh.GetFromJsonAsync<JsonNode>(url); Assert.Equal(50, result!["progressPercent"]!.GetValue<decimal>());
        Assert.Null(result["completedAtUtc"]); Assert.Equal(100, result["lessons"]![0]!["bestScorePercent"]!.GetValue<decimal>());
        Assert.Equal(2, result["attempts"]!.AsArray().Count);
    }
    [PostgresFact]
    public async Task BulkConflictRollsBackWholeSetAndPaginationFiltersAreApplied()
    {
        using var m = application.Browser(); var (org, user) = await Register(m); var (e, id) = await Employee(m); using var employee = e;
        var (e2, second) = await Employee(m); using var secondEmployee = e2;
        var p = await Program(org, user); await Assign(m, p, id);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(m, "/api/learning-assignments", new { learningProgramId = p.Id, employeeIds = new[] { second, id } })).StatusCode);
        Assert.Empty((await secondEmployee.GetFromJsonAsync<JsonNode>("/api/my-learning"))!["items"]!.AsArray());
        var p2 = await Program(org, user);
        var created = await Ok(await Write(m, "/api/learning-assignments", new { learningProgramId = p2.Id, employeeIds = new[] { id, second } }), HttpStatusCode.Created); Assert.Equal(2, created.AsArray().Count);
        var page = await m.GetFromJsonAsync<JsonNode>($"/api/learning-assignments?learningProgramId={p2.Id}&limit=1"); Assert.Single(page!["items"]!.AsArray()); Assert.Equal(1, page["nextOffset"]!.GetValue<int>());
        var filtered = await m.GetFromJsonAsync<JsonNode>($"/api/learning-assignments?learningProgramId={p2.Id}&employeeId={second}"); Assert.Single(filtered!["items"]!.AsArray());
    }

    [PostgresFact]
    public async Task ConcurrentAssignmentsCreateOneRowAndInvalidPublishedStructureIsSafe()
    {
        using var m = application.Browser(); var (org, user) = await Register(m); var (e, id) = await Employee(m); using var employee = e;
        var p = await Program(org, user);
        var request = new { learningProgramId = p.Id, employeeIds = new[] { id } };
        var responses = await Task.WhenAll(Write(m, "/api/learning-assignments", request), Write(m, "/api/learning-assignments", request));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var assigned = await employee.GetFromJsonAsync<JsonNode>("/api/my-learning"); var assignment = assigned!["items"]![0]!["id"]!.GetValue<Guid>();
        using var scope = application.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<LearningDesignerDbContext>();
        var lesson = p.Lessons[0].Id; await db.Set<LearningQuestion>().Where(q => q.LessonId == lesson).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await employee.GetAsync($"/api/my-learning/{assignment}/diagnostic")).StatusCode);
    }

}
