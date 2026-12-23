using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.LearningDesigner;
using SkillRoute.Api.Modules.SalesSimulator;
using static SkillRoute.IntegrationTests.LearningCoachTests;
namespace SkillRoute.IntegrationTests;

[Collection("PostgreSQL schema")]
public sealed class SalesSimulatorTests(PostgresApplication application) : IClassFixture<PostgresApplication>
{
    private readonly LearningCoachTests setup = new(application);
    private static object Input(Guid p) => new { programId = p, title = "Скептичный покупатель", description = "Учебные переговоры", employeeGoal = "Выяснить потребности и согласовать следующий шаг", customerRole = "Директор", situation = "Выбирает CRM", customerBehavior = "Сомневается в затратах", objections = new[] { "Дорого" }, openingMessage = "Здравствуйте. Что вы можете предложить?" };
    private async Task<(HttpClient Manager, HttpClient Employee, Guid Assignment, Guid Scenario, LearningProgram Program)> Ready()
    {
        var manager = application.Browser(); var (org, user) = await Register(manager); var (employee, id) = await setup.Employee(manager); var p = await setup.Program(org, user);
        var assignment = await Assign(manager, p, id); await Ok(await Write(employee, $"/api/my-learning/{assignment}/diagnostic/submit", Submission(p)));
        var scenario = await Ok(await Write(manager, "/api/simulator/scenarios", Input(p.Id)), HttpStatusCode.Created); var sid = scenario["id"]!.GetValue<Guid>();
        await Ok(await Write(manager, $"/api/simulator/scenarios/{sid}/activate", new { version = 1 })); return (manager, employee, assignment, sid, p);
    }
    private static async Task<Guid> Start(HttpClient employee, Guid a, Guid s, Guid? key = null)
    {
        var result = await Ok(await Write(employee, "/api/simulator/sessions", new { assignmentId = a, scenarioId = s, requestId = key ?? Guid.NewGuid() }), HttpStatusCode.Created);
        return result["id"]!.GetValue<Guid>();
    }
    private static Task<HttpResponseMessage> Send(HttpClient e, Guid id, string text = "Какие задачи вам важно решить?", Guid? key = null) => Write(e, $"/api/simulator/sessions/{id}/messages", new { clientMessageId = key ?? Guid.NewGuid(), text });
    [PostgresFact]
    public async Task ScenarioCreationPublicationActivationAndIsolation()
    {
        using var manager = application.Browser(); var (org, user) = await Register(manager); var (e, _) = await setup.Employee(manager); using var employee = e;
        using var other = application.Browser(); var (org2, user2) = await Register(other); var foreign = await setup.Program(org2, user2); var draft = await setup.Program(org, user, false);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(employee, "/api/simulator/scenarios", Input(foreign.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(manager, "/api/simulator/scenarios", Input(foreign.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(manager, "/api/simulator/scenarios", Input(draft.Id))).StatusCode);
        var p = await setup.Program(org, user); var created = await Ok(await Write(manager, "/api/simulator/scenarios", Input(p.Id)), HttpStatusCode.Created); var sid = created["id"]!.GetValue<Guid>();
        Assert.Equal("draft", created["status"]!.GetValue<string>()); Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/simulator/scenarios/{sid}")).StatusCode);
        await Ok(await Write(manager, $"/api/simulator/scenarios/{sid}/activate", new { version = 1 }));
        var body = JsonContent.Create(Input(p.Id)); using var put = new HttpRequestMessage(HttpMethod.Put, $"/api/simulator/scenarios/{sid}") { Content = body };
        var csrf = await manager.GetFromJsonAsync<JsonNode>("/api/auth/csrf-token"); put.Headers.Add("X-CSRF-Token", csrf!["csrfToken"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.SendAsync(put)).StatusCode);
        Assert.Single((await manager.GetFromJsonAsync<JsonNode>("/api/simulator/scenarios"))!["items"]!.AsArray());
    }
    [PostgresFact]
    public async Task PracticeRequiresAssignmentAndDiagnosticAndHidesScenarioInstructions()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee;
        var (other, id) = await setup.Employee(manager); using var colleague = other;
        Assert.Equal(HttpStatusCode.NotFound, (await Write(colleague, "/api/simulator/sessions", new { assignmentId = env.Assignment, scenarioId = env.Scenario, requestId = Guid.NewGuid() })).StatusCode);
        var a = await Assign(manager, env.Program, id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Write(colleague, "/api/simulator/sessions", new { assignmentId = a, scenarioId = env.Scenario, requestId = Guid.NewGuid() })).StatusCode);
        var available = await employee.GetStringAsync($"/api/my-learning/{env.Assignment}/simulator/scenarios"); Assert.DoesNotContain("customerBehavior", available); Assert.DoesNotContain("objections", available); Assert.DoesNotContain("openingMessage", available);
        var key = Guid.NewGuid(); var session = await Start(employee, env.Assignment, env.Scenario, key); Assert.Equal(session, await Start(employee, env.Assignment, env.Scenario, key));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(employee, "/api/simulator/sessions", new { assignmentId = env.Assignment, scenarioId = env.Scenario, requestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(manager, "/api/simulator/sessions", new { assignmentId = env.Assignment, scenarioId = env.Scenario, requestId = Guid.NewGuid() })).StatusCode);
        var dto = await employee.GetStringAsync($"/api/simulator/sessions/{session}"); Assert.DoesNotContain("scenarioSnapshot", dto); Assert.DoesNotContain("customerBehavior", dto);
    }
    [PostgresFact]
    public async Task FullDialogueEvaluationHistoryAndManagerResultsPersistWithoutChangingLearningCompletion()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee; var id = await Start(employee, env.Assignment, env.Scenario); var url = $"/api/simulator/sessions/{id}";
        Assert.Equal(HttpStatusCode.Conflict, (await Write(employee, url + "/complete", new { })).StatusCode);
        var response = await Ok(await Send(employee, id)); Assert.Equal(3, response["messages"]!.AsArray().Count);
        var completions = await Task.WhenAll(Write(employee, url + "/complete", new { }), Write(employee, url + "/complete", new { }));
        var done = await Ok(completions[0]); await Ok(completions[1]); Assert.Equal("completed", done["evaluationStatus"]!.GetValue<string>());
        Assert.Equal(60, done["evaluation"]!["scorePercent"]!.GetValue<int>()); Assert.Equal(5, done["evaluation"]!["result"]!["criteria"]!.AsArray().Count);
        await Ok(await Write(employee, url + "/complete", new { })); Assert.Equal(HttpStatusCode.Conflict, (await Write(employee, url + "/evaluation/retry", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(employee, id)).StatusCode);
        var grade = await employee.GetFromJsonAsync<JsonNode>(url + "/evaluation"); Assert.Equal(15, grade!["totalScore"]!.GetValue<int>());
        var history = await employee.GetFromJsonAsync<JsonNode>($"/api/my-learning/{env.Assignment}/simulator/sessions"); Assert.Single(history!["items"]!.AsArray());
        var results = await manager.GetFromJsonAsync<JsonNode>("/api/simulator/results"); Assert.Single(results!["items"]!.AsArray());
        var learning = await employee.GetFromJsonAsync<JsonNode>($"/api/my-learning/{env.Assignment}"); Assert.Equal(0, learning!["progressPercent"]!.GetValue<decimal>()); Assert.Null(learning["completedAtUtc"]);
        await using var scope = application.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<SimulatorDbContext>(); Assert.Equal(3, await db.Messages.CountAsync(m => m.SessionId == id)); Assert.Single(await db.Evaluations.Where(e => e.SessionId == id).ToArrayAsync());
    }
    [PostgresFact]
    public async Task MessageReplayOrderingAndLimitsAreEnforced()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee; var id = await Start(employee, env.Assignment, env.Scenario); var key = Guid.NewGuid();
        var pair = await Task.WhenAll(Send(employee, id, key: key), Send(employee, id, key: key)); foreach (var r in pair) await Ok(r);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(employee, id, "Изменённый текст", key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(employee, id, new string('x', 1001))).StatusCode);
        for (var i = 1; i < 8; i++) await Ok(await Send(employee, id));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(employee, id)).StatusCode);
        var saved = await employee.GetFromJsonAsync<JsonNode>($"/api/simulator/sessions/{id}"); var messages = saved!["messages"]!.AsArray(); Assert.Equal(17, messages.Count); Assert.Equal(Enumerable.Range(1, 17), messages.Select(m => m!["sequenceNumber"]!.GetValue<int>()));
    }
    [PostgresFact]
    public async Task SessionLimitArchiveAndSnapshotPreservation()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee;
        for (var i = 0; i < 3; i++) { var id = await Start(employee, env.Assignment, env.Scenario); await Ok(await Send(employee, id)); await Ok(await Write(employee, $"/api/simulator/sessions/{id}/complete", new { })); }
        Assert.Equal(HttpStatusCode.Conflict, (await Write(employee, "/api/simulator/sessions", new { assignmentId = env.Assignment, scenarioId = env.Scenario, requestId = Guid.NewGuid() })).StatusCode);
        await Ok(await Write(manager, $"/api/simulator/scenarios/{env.Scenario}/archive", new { version = 2 }));
        Assert.Empty((await employee.GetFromJsonAsync<JsonNode>($"/api/my-learning/{env.Assignment}/simulator/scenarios"))!.AsArray());
        var history = await employee.GetFromJsonAsync<JsonNode>($"/api/my-learning/{env.Assignment}/simulator/sessions"); Assert.Equal(3, history!["items"]!.AsArray().Count); Assert.All(history["items"]!.AsArray(), s => Assert.Equal("Скептичный покупатель", s!["title"]!.GetValue<string>()));
    }
    [PostgresFact]
    public async Task EverySessionResourceChecksOwnerAndOrganizationAndCsrf()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee; var id = await Start(employee, env.Assignment, env.Scenario);
        var (c, _) = await setup.Employee(manager); using var colleague = c; using var foreign = application.Browser(); await Register(foreign);
        foreach (var suffix in new[] { "", "/evaluation" }) { Assert.Equal(HttpStatusCode.NotFound, (await colleague.GetAsync($"/api/simulator/sessions/{id}" + suffix)).StatusCode); Assert.Equal(HttpStatusCode.NotFound, (await foreign.GetAsync($"/api/simulator/sessions/{id}" + suffix)).StatusCode); }
        Assert.Equal(HttpStatusCode.NotFound, (await Send(colleague, id)).StatusCode);
        foreach (var suffix in new[] { "/complete", "/evaluation/retry" }) Assert.Equal(HttpStatusCode.NotFound, (await Write(colleague, $"/api/simulator/sessions/{id}" + suffix, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync($"/api/simulator/sessions/{id}/messages", new { clientMessageId = Guid.NewGuid(), text = "Сообщение" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.GetAsync($"/api/my-learning/{env.Assignment}/simulator/sessions")).StatusCode);
        Assert.Empty((await foreign.GetFromJsonAsync<JsonNode>("/api/simulator/results"))!["items"]!.AsArray());
    }
    [PostgresFact]
    public async Task ProviderFailureRollsBackTurnAndFailedEvaluationHasBoundedRetry()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee; var id = await Start(employee, env.Assignment, env.Scenario);
        var fake = new FaultClient(); using var failedApp = application.WithWebHostBuilder(b => { b.UseSetting("Simulator:EvaluationRetrySeconds", "0"); b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ILlmClient>(fake))); });
        using var browser = failedApp.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var profile = await employee.GetFromJsonAsync<JsonNode>("/api/auth/me"); await Ok(await Write(browser, "/api/auth/login", new { email = profile!["email"]!.GetValue<string>(), password = "Example!Password945" }));
        fake.Mode = "dialogue"; Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Send(browser, id)).StatusCode);
        var saved = await employee.GetFromJsonAsync<JsonNode>($"/api/simulator/sessions/{id}"); Assert.Single(saved!["messages"]!.AsArray());
        fake.Mode = ""; await Ok(await Send(browser, id)); fake.Mode = "evaluation";
        Assert.Equal(HttpStatusCode.BadGateway, (await Write(browser, $"/api/simulator/sessions/{id}/complete", new { })).StatusCode);
        var failed = await employee.GetFromJsonAsync<JsonNode>($"/api/simulator/sessions/{id}"); Assert.Equal("failed", failed!["evaluationStatus"]!.GetValue<string>()); Assert.Equal(3, failed["messages"]!.AsArray().Count); Assert.Null(failed["evaluation"]);
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.BadGateway, (await Write(browser, $"/api/simulator/sessions/{id}/evaluation/retry", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(browser, $"/api/simulator/sessions/{id}/evaluation/retry", new { })).StatusCode);
        Assert.Equal(3, fake.EvaluationCalls);
    }
    [PostgresFact]
    public async Task SuccessfulEvaluationRetryAndNewLoginRestoreTranscript()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee; var id = await Start(employee, env.Assignment, env.Scenario); await Ok(await Send(employee, id));
        var fake = new FaultClient { Mode = "evaluation" }; using var failedApp = application.WithWebHostBuilder(b => { b.UseSetting("Simulator:EvaluationRetrySeconds", "0"); b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ILlmClient>(fake))); });
        using var browser = failedApp.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var profile = await employee.GetFromJsonAsync<JsonNode>("/api/auth/me"); await Ok(await Write(browser, "/api/auth/login", new { email = profile!["email"]!.GetValue<string>(), password = "Example!Password945" }));
        await Write(browser, $"/api/simulator/sessions/{id}/complete", new { }); fake.Mode = ""; var result = await Ok(await Write(browser, $"/api/simulator/sessions/{id}/evaluation/retry", new { })); Assert.Equal("completed", result["evaluationStatus"]!.GetValue<string>()); Assert.Equal(2, fake.EvaluationCalls);
        using var fresh = application.Browser(); await Ok(await Write(fresh, "/api/auth/login", new { email = profile["email"]!.GetValue<string>(), password = "Example!Password945" }));
        var saved = await fresh.GetFromJsonAsync<JsonNode>($"/api/simulator/sessions/{id}"); Assert.Equal(3, saved!["messages"]!.AsArray().Count); Assert.NotNull(saved["evaluation"]);
    }
    [PostgresFact]
    public async Task EvaluationCancellationConsumesAttemptAndRateLimitRespectsProviderRetryAfter()
    {
        var env = await Ready(); using var manager = env.Manager; using var employee = env.Employee;
        var fake = new FaultClient(); using var failedApp = application.WithWebHostBuilder(b => { b.UseSetting("Simulator:EvaluationRetrySeconds", "0"); b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ILlmClient>(fake))); });
        using var browser = failedApp.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var profile = await employee.GetFromJsonAsync<JsonNode>("/api/auth/me"); await Ok(await Write(browser, "/api/auth/login", new { email = profile!["email"]!.GetValue<string>(), password = "Example!Password945" }));
        var id = await Start(employee, env.Assignment, env.Scenario); await Ok(await Send(employee, id)); fake.Mode = "cancel";
        await Write(browser, $"/api/simulator/sessions/{id}/complete", new { });
        var cancelled = await employee.GetFromJsonAsync<JsonNode>($"/api/simulator/sessions/{id}"); Assert.Equal("failed", cancelled!["evaluationStatus"]!.GetValue<string>()); Assert.Equal("ai_cancelled", cancelled["evaluationError"]!.GetValue<string>()); Assert.Equal(1, cancelled["evaluationAttempts"]!.GetValue<int>());
        fake.Mode = ""; await Ok(await Write(browser, $"/api/simulator/sessions/{id}/evaluation/retry", new { }));
        var second = await Start(employee, env.Assignment, env.Scenario); await Ok(await Send(employee, second)); fake.Mode = "rate";
        var response = await Write(browser, $"/api/simulator/sessions/{second}/complete", new { }); Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode); Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter!.Delta);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(browser, $"/api/simulator/sessions/{second}/evaluation/retry", new { })).StatusCode);
    }
    private sealed class FaultClient : ILlmClient
    {
        internal string Mode = ""; internal int EvaluationCalls;
        public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken token)
        {
            if (request.SchemaName == "sales_evaluation") { EvaluationCalls++; if (Mode == "cancel") return Task.FromCanceled<LlmCompletion>(new CancellationToken(true)); if (Mode == "rate") throw new LlmFailure(429, "ai_rate_limited", "Synthetic rate limit.", 30); if (Mode == "evaluation") return Task.FromResult(new LlmCompletion("{}", "stop", null, null)); }
            if (request.SchemaName == "sales_dialogue" && Mode == "dialogue") throw new LlmFailure(503, "ai_unavailable", "Synthetic provider outage.");
            return new FakeLlmClient().CompleteAsync(request, token);
        }
    }
}
