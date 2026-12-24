using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace SkillRoute.IntegrationTests;

[Collection("PostgreSQL schema")]
internal sealed class TestAccounts(PostgresApplication application)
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
        await Ok(await Write(c, "/api/auth/register", new { organizationName = "Simulator tests", firstName = "Test", lastName = "Manager", email, password = Password }), HttpStatusCode.Created);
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
}
