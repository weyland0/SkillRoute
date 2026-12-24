using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using static SkillRoute.IntegrationTests.TestAccounts;
namespace SkillRoute.IntegrationTests;
[Collection("PostgreSQL schema")]
public sealed class ReportingTests(PostgresApplication app):IClassFixture<PostgresApplication>
{
    [PostgresFact]
    public async Task EmptyReportsAreRealAndRoleIsEnforced()
    {
        using var manager=app.Browser();await Register(manager);var(e,_)=await new TestAccounts(app).Employee(manager);using var employee=e;
        var overview=await Ok(await manager.GetAsync("/api/reports/overview"));Assert.Equal(1,overview["employeeCount"]!.GetValue<int>());Assert.Equal(0,overview["sessionCount"]!.GetValue<int>());Assert.Null(overview["averageScore"]);
        var report=await Ok(await employee.GetAsync("/api/my-reports/sales-performance"));Assert.Null(report["metrics"]!["averageScore"]);Assert.Empty(report["history"]!["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.Forbidden,(await employee.GetAsync("/api/reports/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await manager.GetAsync("/api/reports/sales-performance?limit=101")).StatusCode);
        foreach(var old in new[]{"/api/programs","/api/my-learning","/api/learning-assignments","/api/reports/programs"})Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(old)).StatusCode);
    }
    [PostgresFact]
    public async Task PracticeReportsKeepEvidenceAdviceAndOrganizationOwnerIsolation()
    {
        using var manager=app.Browser();await Register(manager);var setup=new TestAccounts(app);var(e,_)=await setup.Employee(manager);using var employee=e;var(c,_)=await setup.Employee(manager);using var colleague=c;
        var scenario=await Ok(await Write(manager,"/api/simulator/scenarios",new {documentIds=Array.Empty<Guid>(),title="Продажи",description="Сценарий",employeeGoal="Уточнить потребность",customerRole="Клиент",situation="Покупка",customerBehavior="Сомнение",customerNeeds="Решить задачу",objections=new[]{"Цена"},openingMessage="Здравствуйте"}),HttpStatusCode.Created);var sid=scenario["id"]!.GetValue<Guid>();await Ok(await Write(manager,$"/api/simulator/scenarios/{sid}/activate",new {version=1}));
        var session=await Ok(await Write(employee,"/api/simulator/sessions",new {scenarioId=sid,requestId=Guid.NewGuid()}),HttpStatusCode.Created);var id=session["id"]!.GetValue<Guid>();await Ok(await Write(employee,$"/api/simulator/sessions/{id}/messages",new {clientMessageId=Guid.NewGuid(),text="Что вам необходимо?"}));await Ok(await Write(employee,$"/api/simulator/sessions/{id}/complete",new{}));
        var report=await Ok(await manager.GetAsync("/api/reports/sales-performance"));Assert.Equal(60,report["metrics"]!["averageScore"]!.GetValue<decimal>());Assert.Single(report["history"]!["items"]!.AsArray());Assert.Equal(5,report["criteria"]!.AsArray().Count);Assert.NotEmpty(report["metrics"]!["latest"]!["result"]!["recommendations"]!.AsArray());
        Assert.Empty((await Ok(await colleague.GetAsync("/api/my-reports/sales-performance")))["history"]!["items"]!.AsArray());
        using var foreign=app.Browser();await Register(foreign);Assert.Equal(0,(await Ok(await foreign.GetAsync("/api/reports/overview")))["sessionCount"]!.GetValue<int>());Assert.Empty((await Ok(await foreign.GetAsync($"/api/reports/sales-performance?scenarioId={sid}")))["history"]!["items"]!.AsArray());
    }
}
