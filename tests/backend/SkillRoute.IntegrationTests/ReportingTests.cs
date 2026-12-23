using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.LearningAndAssessment;
using SkillRoute.Api.Modules.LearningDesigner;
using SkillRoute.Api.Modules.SalesSimulator;
using static SkillRoute.IntegrationTests.LearningCoachTests;
namespace SkillRoute.IntegrationTests;
[Collection("PostgreSQL schema")]
public sealed class ReportingTests(PostgresApplication application):IClassFixture<PostgresApplication>
{
    private readonly LearningCoachTests setup=new(application);
    private sealed record Fixture(HttpClient Manager,HttpClient Employee,Guid Organization,Guid EmployeeId,Guid Program,Guid Assignment,Guid Scenario,Guid Latest);
    private async Task<Fixture> Seed()
    {
        var m=application.Browser();var(org,user)=await Register(m);var(e,id)=await setup.Employee(m);var(e2,id2)=await setup.Employee(m);var(e3,id3)=await setup.Employee(m);e2.Dispose();
        var p=await setup.Program(org,user);_ = await setup.Program(org,user,false);
        var a=await Assign(m,p,id);await Assign(m,p,id2);var a3=await Assign(m,p,id3);
        await Ok(await Write(e,$"/api/my-learning/{a}/diagnostic/submit",Submission(p)));
        await Ok(await Write(e3,$"/api/my-learning/{a3}/diagnostic/submit",Submission(p,option:1)));
        foreach(var l in p.Lessons){await Ok(await Write(e,$"/api/my-learning/{a}/lessons/{l.Id}/attempts",Submission(p,l.Id,1)));await Ok(await Write(e,$"/api/my-learning/{a}/lessons/{l.Id}/attempts",Submission(p,l.Id)));}
        for(var i=0;i<3;i++)await Ok(await Write(e3,$"/api/my-learning/{a3}/lessons/{p.Lessons[0].Id}/attempts",Submission(p,p.Lessons[0].Id,1)));e3.Dispose();
        await using var scope=application.Services.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<SimulatorDbContext>();
        var scenario=new SimulationScenario{Id=Guid.NewGuid(),OrganizationId=org,ProgramId=p.Id,Status="active",Title="Практика",Description="Описание",EmployeeGoal="Цель",CustomerRole="Клиент",Situation="Ситуация",CustomerBehavior="Сомнение",Objections=["Дорого"],OpeningMessage="Здравствуйте",CreatedAtUtc=DateTimeOffset.UtcNow};
        var second=new SimulationScenario{Id=Guid.NewGuid(),OrganizationId=org,ProgramId=p.Id,Status="active",Title="Другая практика",Description="Описание",EmployeeGoal="Цель",CustomerRole="Клиент",Situation="Ситуация",CustomerBehavior="Сомнение",Objections=["Дорого"],OpeningMessage="Здравствуйте",CreatedAtUtc=DateTimeOffset.UtcNow};db.Scenarios.AddRange(scenario,second);await db.SaveChangesAsync();Guid latest=Guid.Empty;
        for(var i=0;i<4;i++)
        {
            var s=new SimulationSession{Id=Guid.NewGuid(),OrganizationId=org,EmployeeId=id,AssignmentId=a,ProgramId=p.Id,ScenarioId=i==3?second.Id:scenario.Id,StartRequestId=Guid.NewGuid(),StartedAtUtc=new DateTimeOffset(2026,1,i+1,0,0,0,TimeSpan.Zero),Status=i==3?"active":"completed",CompletedAtUtc=i==3?null:new DateTimeOffset(2026,1,i+1,0,1,0,TimeSpan.Zero),EvaluationStatus=i<2?"completed":i==2?"failed":"notStarted",ScenarioSnapshot="{}",EvaluationError=i==2?"ai_unavailable":null};
            if(i<2){int[] scores=i==0?[1,4,5,5,5]:[1,2,2,2,3];var result=new EvaluationResult(SimulationRules.CriterionCodes.Select((code,index)=>new Criterion(code,scores[index],"Объяснение",[2])).ToArray(),["Сильная сторона"],["Ошибка"],[i==0?"Первая рекомендация":"Последняя сохранённая рекомендация"],"Учебная обратная связь");s.Evaluation=new(){Id=Guid.NewGuid(),SessionId=s.Id,Provider="Fake",ModelName="fake",TotalScore=SimulationRules.Total(result),ScorePercent=SimulationRules.Percent(result),ResultJson=JsonSerializer.Serialize(result,SimulationRules.Json),CreatedAtUtc=s.CompletedAtUtc!.Value};if(i==1)latest=s.Id;}
            s.Messages.AddRange([new(){Id=Guid.NewGuid(),SessionId=s.Id,SequenceNumber=1,Role="customer",Content="Не загружать полный диалог в отчёт",CreatedAtUtc=s.StartedAtUtc},new(){Id=Guid.NewGuid(),SessionId=s.Id,SequenceNumber=2,Role="employee",Content="Учебная реплика",CreatedAtUtc=s.StartedAtUtc}]);db.Sessions.Add(s);
        }
        await db.SaveChangesAsync();return new(m,e,org,id,p.Id,a,scenario.Id,latest);
    }
    private static async Task<JsonNode> Get(HttpClient c,string url)=>await Ok(await c.GetAsync(url));
    [PostgresFact] public async Task EmptyOrganizationReturnsNullMetricsAndPublishedUnassignedCourseIsVisible()
    {
        using var m=application.Browser();var(org,user)=await Register(m);var overview=await Get(m,"/api/reports/overview");Assert.Equal(0,overview["employeeCount"]!.GetValue<int>());Assert.Null(overview["learning"]!["averageProgress"]);
        var p=await setup.Program(org,user);var report=await Get(m,$"/api/reports/programs/{p.Id}");Assert.Equal(0,report["metrics"]!["assignmentCount"]!.GetValue<int>());Assert.Null(report["metrics"]!["completionRate"]);Assert.Empty(report["assignments"]!["items"]!.AsArray());
        var sales=await Get(m,"/api/reports/sales-performance");Assert.Null(sales["metrics"]!["averageScore"]);Assert.All(sales["criteria"]!.AsArray(),x=>Assert.Null(x!["needsPractice"]));
    }
    [PostgresFact] public async Task OrganizationProgramEmployeeAndAssignmentMetricsUsePersistedBestsAndDenominators()
    {
        var f=await Seed();using var m=f.Manager;using var e=f.Employee;
        var org=await Get(m,"/api/reports/overview");Assert.Equal(3,org["employeeCount"]!.GetValue<int>());Assert.Equal(1,org["publishedProgramCount"]!.GetValue<int>());var stats=org["learning"]!;
        Assert.Equal(3,stats["assignmentCount"]!.GetValue<int>());Assert.Equal(1,stats["notStartedCount"]!.GetValue<int>());Assert.Equal(1,stats["inProgressCount"]!.GetValue<int>());Assert.Equal(1,stats["completedCount"]!.GetValue<int>());Assert.Equal(33.33m,stats["averageProgress"]!.GetValue<decimal>());Assert.Equal(50,stats["averageDiagnosticScore"]!.GetValue<decimal>());Assert.Equal(2,stats["diagnosticCount"]!.GetValue<int>());Assert.Equal(66.67m,stats["averageBestTestScore"]!.GetValue<decimal>());
        var p=await Get(m,$"/api/reports/programs/{f.Program}");Assert.Equal(33.33m,p["metrics"]!["completionRate"]!.GetValue<decimal>());Assert.Equal(2,p["lessons"]!.AsArray().Count);Assert.Equal(1,p["lessons"]![0]!["exhaustedCount"]!.GetValue<int>());
        var employee=await Get(m,$"/api/reports/employees/{f.EmployeeId}");Assert.Equal(100,employee["metrics"]!["averageProgress"]!.GetValue<decimal>());
        var detail=await Get(m,$"/api/reports/assignments/{f.Assignment}");Assert.NotNull(detail["learning"]!["assignment"]!["diagnosticCompletedAtUtc"]);Assert.Equal(4,detail["learning"]!["attempts"]!.AsArray().Count);Assert.All(detail["learning"]!["lessons"]!.AsArray(),l=>Assert.NotNull(l!["passedAtUtc"]));Assert.Equal(2,detail["learning"]!["diagnosticTopics"]!.AsArray().Count);
        var json=detail.ToJsonString();Assert.DoesNotContain("correctOptionIndex",json);Assert.DoesNotContain("scenarioSnapshot",json);Assert.DoesNotContain("Не загружать полный диалог",json);Assert.DoesNotContain("content",json.ToLowerInvariant());
    }
    [PostgresFact] public async Task SalesReportsExcludeMissingAndFailedGradesAndPreserveLatestAdviceAndWeakSkills()
    {
        var f=await Seed();using var m=f.Manager;using var e=f.Employee;var report=await Get(m,$"/api/reports/employees/{f.EmployeeId}/sales-performance");var metrics=report["metrics"]!;
        Assert.Equal(4,metrics["sessionCount"]!.GetValue<int>());Assert.Equal(3,metrics["completedCount"]!.GetValue<int>());Assert.Equal(2,metrics["evaluatedCount"]!.GetValue<int>());Assert.Equal(1,metrics["failedCount"]!.GetValue<int>());Assert.Equal(60,metrics["averageScore"]!.GetValue<decimal>());Assert.Equal(80,metrics["bestScore"]!.GetValue<int>());Assert.Equal(f.Latest,metrics["latest"]!["sessionId"]!.GetValue<Guid>());Assert.Contains("Последняя сохранённая",metrics["latest"]!["result"]!["recommendations"]![0]!.GetValue<string>());
        Assert.Equal("Coach test",report["history"]!["items"]![0]!["programTitle"]!.GetValue<string>());Assert.Equal("Test Employee",report["history"]!["items"]![0]!["employeeName"]!.GetValue<string>());
        var criteria=report["criteria"]!.AsArray();Assert.Equal(5,criteria.Count);Assert.Single(criteria,x=>x!["needsPractice"]!.GetValue<bool>());Assert.Equal(1,criteria[0]!["averageScore"]!.GetValue<decimal>());
        Assert.Equal(2,report["history"]!["items"]!.AsArray().Count(x=>x!["scorePercent"] is null));
        var own=await Get(e,"/api/my-reports/sales-performance");Assert.Equal(60,own["metrics"]!["averageScore"]!.GetValue<decimal>());
    }
    [PostgresFact] public async Task FiltersPaginationAndUtcIntervalBoundariesAreAppliedBeforeAggregation()
    {
        var f=await Seed();using var m=f.Manager;using var e=f.Employee;
        var org=await Get(m,"/api/reports/overview?status=notStarted");Assert.Equal(1,org["learning"]!["assignmentCount"]!.GetValue<int>());Assert.Equal(0,org["learning"]!["averageProgress"]!.GetValue<decimal>());
        var page=await Get(m,$"/api/reports/programs/{f.Program}?limit=1");Assert.Single(page["assignments"]!["items"]!.AsArray());Assert.Equal(1,page["assignments"]!["nextOffset"]!.GetValue<int>());
        var period=await Get(m,"/api/reports/sales-performance?fromUtc=2026-01-01T00:00:00Z&toUtc=2026-01-02T00:00:00Z");Assert.Equal(1,period["metrics"]!["sessionCount"]!.GetValue<int>());Assert.Equal(80,period["metrics"]!["averageScore"]!.GetValue<decimal>());
        var failed=await Get(m,$"/api/reports/sales-performance?scenarioId={f.Scenario}&evaluationStatus=failed");Assert.Equal(1,failed["metrics"]!["sessionCount"]!.GetValue<int>());Assert.Null(failed["metrics"]!["averageScore"]);
        foreach(var suffix in new[]{"?limit=0","?offset=-1","?status=unknown","?evaluationStatus=unknown","?fromUtc=2026-02-01T00:00:00Z&toUtc=2026-01-01T00:00:00Z"})Assert.Equal(HttpStatusCode.BadRequest,(await m.GetAsync("/api/reports/overview"+suffix)).StatusCode);
    }
    [PostgresFact] public async Task OrganizationRolesOwnersAndReadOnlyRoutesAreEnforced()
    {
        var f=await Seed();using var m=f.Manager;using var e=f.Employee;using var other=application.Browser();await Register(other);var(c,colleagueId)=await setup.Employee(m);using var colleague=c;
        foreach(var path in new[]{"/overview","/programs","/employees","/sales-performance",$"/programs/{f.Program}",$"/employees/{f.EmployeeId}",$"/assignments/{f.Assignment}",$"/employees/{f.EmployeeId}/sales-performance"})Assert.Equal(HttpStatusCode.Forbidden,(await e.GetAsync("/api/reports"+path)).StatusCode);
        foreach(var path in new[]{$"/programs/{f.Program}",$"/employees/{f.EmployeeId}",$"/assignments/{f.Assignment}",$"/employees/{f.EmployeeId}/sales-performance"})Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync("/api/reports"+path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await colleague.GetAsync($"/api/my-reports/assignments/{f.Assignment}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await e.GetAsync($"/api/my-reports/sales-performance?employeeId={colleagueId}")).StatusCode);
        var own=await Get(e,"/api/my-reports/overview");Assert.Equal(f.EmployeeId,own["employee"]!["id"]!.GetValue<Guid>());Assert.Equal(1,own["metrics"]!["assignmentCount"]!.GetValue<int>());
        using var anonymous=application.Browser();Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync("/api/reports/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,(await m.PostAsJsonAsync($"/api/reports/assignments/{f.Assignment}",new{score=100})).StatusCode);
    }
    [PostgresFact] public async Task ReportsNeverCallAiAndQueriesDoNotGrowWithPageSizeOrLoadContent()
    {
        var f=await Seed();using var m=f.Manager;using var e=f.Employee;var counter=new QueryCounter();
        using var factory=application.WithWebHostBuilder(b=>b.UseSetting("Reporting:WeakSkillThreshold","4").ConfigureServices(s=>{
            s.Replace(ServiceDescriptor.Singleton<ILlmClient>(new ForbiddenAi()));
            s.AddDbContext<IdentityDbContext>((_,o)=>o.AddInterceptors(counter));s.AddDbContext<LearningDbContext>((_,o)=>o.AddInterceptors(counter));s.AddDbContext<LearningDesignerDbContext>((_,o)=>o.AddInterceptors(counter));s.AddDbContext<SimulatorDbContext>((_,o)=>o.AddInterceptors(counter));
        }));using var browser=factory.CreateClient(new WebApplicationFactoryClientOptions{BaseAddress=new Uri("https://localhost"),HandleCookies=true});
        var profile=await m.GetFromJsonAsync<JsonNode>("/api/auth/me");await Ok(await Write(browser,"/api/auth/login",new{email=profile!["email"]!.GetValue<string>(),password="Example!Password945"}));
        counter.Commands.Clear();counter.Writes=0;await Get(browser,"/api/reports/employees?limit=1");var first=counter.Commands.Count;
        counter.Commands.Clear();await Get(browser,"/api/reports/employees?limit=100");Assert.True(counter.Commands.Count<=first+1,$"Query count grew: {first} → {counter.Commands.Count}");
        var firstReport=await Get(browser,"/api/reports/sales-performance");var repeated=await Get(browser,"/api/reports/sales-performance");Assert.Equal(firstReport.ToJsonString(),repeated.ToJsonString());Assert.True(firstReport["criteria"]!.AsArray().Single(c=>c!["code"]!.GetValue<string>()=="ProductPresentation")!["needsPractice"]!.GetValue<bool>());Assert.Equal(0,counter.Writes);Assert.DoesNotContain(counter.Commands,c=>c.Contains("\"Content\"") || c.Contains("\"ScenarioSnapshot\"") || c.Contains("\"CourseContext\""));
    }
    private sealed class ForbiddenAi:ILlmClient{public Task<LlmCompletion> CompleteAsync(LlmRequest request,CancellationToken token)=>throw new InvalidOperationException("Reporting must not call AI.");}
    private sealed class QueryCounter:DbCommandInterceptor
    {
        internal readonly List<string> Commands=[];
        internal int Writes;
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,CommandEventData eventData,InterceptionResult<int> result,CancellationToken cancellationToken=default){Writes++;return ValueTask.FromResult(result);}
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken cancellationToken=default){Commands.Add(command.CommandText);return ValueTask.FromResult(result);}
    }
}
