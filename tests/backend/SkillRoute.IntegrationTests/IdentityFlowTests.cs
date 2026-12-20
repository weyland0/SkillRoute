using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkillRoute.Api.Modules.IdentityAndOrganizations;

namespace SkillRoute.IntegrationTests;

[Collection("PostgreSQL schema")]
public sealed class IdentityFlowTests(PostgresApplication application) : IClassFixture<PostgresApplication>
{
    private const string ManagerPassword = "Example!Pass1234";
    private const string EmployeePassword = "Different!Pass567";

    [PostgresFact]
    public async Task RegistrationCreatesOrganizationAndManagerTogether()
    {
        using var browser = application.Browser();
        var account = await Register(browser);
        await using var scope = application.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var user = await db.Users.SingleAsync(user => user.Email == account.Email);
        Assert.Equal(account.OrganizationId, user.OrganizationId);
        Assert.Equal(UserRole.Manager, user.Role);
        Assert.False(user.MustChangePassword);
        Assert.True(await db.Organizations.AnyAsync(organization => organization.Id == user.OrganizationId));
        Assert.NotEqual(ManagerPassword, user.PasswordHash);
    }

    [PostgresFact]
    public async Task FailedIdentityCreationRollsBackOrganization()
    {
        using var browser = application.Browser();
        var name = UniqueName();
        using var response = await Write(browser, HttpMethod.Post, "/api/auth/register",
            new { organizationName = name, firstName = "Test", lastName = "Manager", email = UniqueEmail(), password = "abcdefghijklm" });
        await AssertProblem(response, HttpStatusCode.BadRequest, "invalid_request");
        await using var scope = application.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await db.Organizations.AnyAsync(organization => organization.Name == name));
    }

    [PostgresFact]
    public async Task EmailIsGloballyUniqueAndCaseInsensitive()
    {
        using var browser = application.Browser();
        var account = await Register(browser);
        using var response = await Write(browser, HttpMethod.Post, "/api/auth/register",
            new { organizationName = UniqueName(), firstName = "Other", lastName = "Manager",
                email = account.Email.ToUpperInvariant(), password = ManagerPassword });
        await AssertProblem(response, HttpStatusCode.Conflict, "email_exists");
    }

    [PostgresFact]
    public async Task LoginSetsSecureCookieAndProfileReturnsCurrentIdentity()
    {
        using var browser = application.Browser();
        var account = await Register(browser);
        using var login = await Login(browser, account.Email, ManagerPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), value => value.StartsWith("__Host-SkillRoute.Session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        using var profile = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        var model = await Json(profile);
        Assert.Equal(account.Email, model.GetProperty("email").GetString());
        Assert.Equal(account.OrganizationId, model.GetProperty("organizationId").GetGuid());
        Assert.Equal("manager", model.GetProperty("role").GetString());
    }

    [PostgresFact]
    public async Task WrongPasswordReturnsGenericErrorAndRepeatedFailuresLockAccount()
    {
        using var browser = application.Browser();
        var account = await Register(browser);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var invalid = await Login(browser, account.Email, "wrong-password");
            await AssertProblem(invalid, HttpStatusCode.Unauthorized, "invalid_credentials");
        }

        using var locked = await Login(browser, account.Email, ManagerPassword);
        await AssertProblem(locked, HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [PostgresFact]
    public async Task ProtectedEndpointsChallengeWithoutRedirect()
    {
        using var browser = application.Browser();
        foreach (var route in new[] { "/api/auth/me", "/api/organization", "/api/employees" })
        {
            using var response = await browser.GetAsync(route);
            await AssertProblem(response, HttpStatusCode.Unauthorized, "unauthenticated");
            Assert.Null(response.Headers.Location);
        }
    }

    [PostgresFact]
    public async Task WritesRequireAntiforgeryToken()
    {
        using var browser = application.Browser();
        using var response = await browser.PostAsJsonAsync("/api/auth/register",
            new { organizationName = UniqueName(), firstName = "Test", lastName = "Manager", email = UniqueEmail(), password = ManagerPassword });
        await AssertProblem(response, HttpStatusCode.Forbidden, "csrf_invalid");
    }

    [PostgresFact]
    public async Task ManagerCreatesEmployeeAndOnlyCreationReturnsTemporaryPassword()
    {
        using var browser = application.Browser();
        var manager = await RegisterAndLogin(browser);
        var employee = await CreateEmployee(browser);
        var row = await browser.GetFromJsonAsync<JsonElement>("/api/employees/" + employee.Id);
        Assert.False(row.TryGetProperty("temporaryPassword", out _));
        Assert.False(row.TryGetProperty("passwordHash", out _));
        await using var scope = application.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.FindAsync(employee.Id);
        Assert.NotNull(stored);
        Assert.Equal(manager.OrganizationId, stored.OrganizationId);
        Assert.Equal(UserRole.Employee, stored.Role);
        Assert.True(stored.MustChangePassword);
        Assert.NotEqual(employee.TemporaryPassword, stored.PasswordHash);
    }

    [PostgresFact]
    public async Task EmployeeCannotCreateEmployeeEvenAfterChangingPassword()
    {
        using var manager = application.Browser();
        await RegisterAndLogin(manager);
        var employee = await CreateEmployee(manager);
        using var employeeBrowser = application.Browser();
        await SetPermanentPassword(employeeBrowser, employee);
        using var denied = await Write(employeeBrowser, HttpMethod.Post, "/api/employees",
            new { firstName = "New", lastName = "Employee", email = UniqueEmail() });
        await AssertProblem(denied, HttpStatusCode.Forbidden, "forbidden");
    }

    [PostgresFact]
    public async Task OrganizationUsesSessionAndListsOnlyItsOwnEmployees()
    {
        using var first = application.Browser();
        using var second = application.Browser();
        var account = await RegisterAndLogin(first);
        var own = await CreateEmployee(first);
        await RegisterAndLogin(second);
        var foreign = await CreateEmployee(second);
        var organization = await first.GetFromJsonAsync<JsonElement>("/api/organization?organizationId=" + Guid.NewGuid());
        Assert.Equal(account.OrganizationId, organization.GetProperty("id").GetGuid());
        var employees = await first.GetFromJsonAsync<JsonElement>("/api/employees");
        var entry = Assert.Single(employees.GetProperty("items").EnumerateArray());
        Assert.Equal(own.Id, entry.GetProperty("id").GetGuid());
        Assert.NotEqual(foreign.Id, entry.GetProperty("id").GetGuid());
    }

    [PostgresFact]
    public async Task CannotReadOrChangeEmployeeInAnotherOrganization()
    {
        using var first = application.Browser();
        using var second = application.Browser();
        await RegisterAndLogin(first);
        await RegisterAndLogin(second);
        var employee = await CreateEmployee(second);
        using var read = await first.GetAsync("/api/employees/" + employee.Id);
        await AssertProblem(read, HttpStatusCode.NotFound, "not_found");
        using var change = await Write(first, HttpMethod.Patch, "/api/employees/" + employee.Id + "/access", new { isActive = false });
        await AssertProblem(change, HttpStatusCode.NotFound, "not_found");
    }

    [PostgresFact]
    public async Task TemporaryPasswordRestrictsBusinessAccessUntilSuccessfulChange()
    {
        using var manager = application.Browser();
        using var browser = application.Browser();
        await RegisterAndLogin(manager);
        var employee = await CreateEmployee(manager);
        using var login = await Login(browser, employee.Email, employee.TemporaryPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var before = await browser.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.True(before.GetProperty("mustChangePassword").GetBoolean());
        using var blocked = await browser.GetAsync("/api/organization");
        await AssertProblem(blocked, HttpStatusCode.Forbidden, "password_change_required");

        using var wrong = await Write(browser, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = "Wrong!Password123", newPassword = EmployeePassword });
        await AssertProblem(wrong, HttpStatusCode.BadRequest, "invalid_request");
        using var stillBlocked = await browser.GetAsync("/api/organization");
        await AssertProblem(stillBlocked, HttpStatusCode.Forbidden, "password_change_required");

        using var changed = await Write(browser, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = employee.TemporaryPassword, newPassword = EmployeePassword });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.False((await Json(changed)).GetProperty("mustChangePassword").GetBoolean());
        using var allowed = await browser.GetAsync("/api/organization");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        using var newBrowser = application.Browser();
        using var oldLogin = await Login(newBrowser, employee.Email, employee.TemporaryPassword);
        await AssertProblem(oldLogin, HttpStatusCode.Unauthorized, "invalid_credentials");
        using var newLogin = await Login(newBrowser, employee.Email, EmployeePassword);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [PostgresFact]
    public async Task DisablingEmployeeRevokesExistingSessionAndReenablingAllowsFreshLogin()
    {
        using var manager = application.Browser();
        using var browser = application.Browser();
        await RegisterAndLogin(manager);
        var employee = await CreateEmployee(manager);
        await SetPermanentPassword(browser, employee);
        var access = "/api/employees/" + employee.Id + "/access";
        using var disabled = await Write(manager, HttpMethod.Patch, access, new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        using var revoked = await browser.GetAsync("/api/auth/me");
        await AssertProblem(revoked, HttpStatusCode.Unauthorized, "unauthenticated");
        using var blocked = await Login(browser, employee.Email, EmployeePassword);
        await AssertProblem(blocked, HttpStatusCode.Unauthorized, "invalid_credentials");
        using var enabled = await Write(manager, HttpMethod.Patch, access, new { isActive = true });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        using var active = await Login(browser, employee.Email, EmployeePassword);
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
    }

    [PostgresFact]
    public async Task LogoutClearsSession()
    {
        using var browser = application.Browser();
        await RegisterAndLogin(browser);
        using var logout = await Write(browser, HttpMethod.Post, "/api/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var profile = await browser.GetAsync("/api/auth/me");
        await AssertProblem(profile, HttpStatusCode.Unauthorized, "unauthenticated");
    }

    private static async Task<Account> RegisterAndLogin(HttpClient browser)
    {
        var account = await Register(browser);
        using var login = await Login(browser, account.Email, ManagerPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return account;
    }

    private static async Task<Account> Register(HttpClient browser)
    {
        var email = UniqueEmail();
        using var response = await Write(browser, HttpMethod.Post, "/api/auth/register",
            new { organizationName = UniqueName(), firstName = "Test", lastName = "Manager", email, password = ManagerPassword });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return new Account(email, (await Json(response)).GetProperty("organizationId").GetGuid());
    }

    private static async Task<Employee> CreateEmployee(HttpClient browser)
    {
        var email = UniqueEmail();
        using var response = await Write(browser, HttpMethod.Post, "/api/employees",
            new { firstName = "New", lastName = "Employee", email });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await Json(response);
        return new Employee(result.GetProperty("employee").GetProperty("id").GetGuid(), email,
            result.GetProperty("temporaryPassword").GetString()!);
    }

    private static async Task SetPermanentPassword(HttpClient browser, Employee employee)
    {
        using var login = await Login(browser, employee.Email, employee.TemporaryPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var changed = await Write(browser, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = employee.TemporaryPassword, newPassword = EmployeePassword });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }

    private static Task<HttpResponseMessage> Login(HttpClient browser, string email, string password) =>
        Write(browser, HttpMethod.Post, "/api/auth/login", new { email, password });

    private static async Task<HttpResponseMessage> Write(HttpClient browser, HttpMethod method, string path, object? body = null)
    {
        var csrf = await browser.GetFromJsonAsync<JsonElement>("/api/auth/csrf-token");
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-Token", csrf.GetProperty("csrfToken").GetString());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await browser.SendAsync(request);
    }

    private static async Task AssertProblem(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var payload = await Json(response);
        Assert.Equal(code, payload.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("traceId").GetString()));
    }

    private static Task<JsonElement> Json(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();
    private static string UniqueEmail() => $"skillroute-{Guid.NewGuid():N}@example.test";
    private static string UniqueName() => $"SkillRoute test {Guid.NewGuid():N}";
    private sealed record Account(string Email, Guid OrganizationId);
    private sealed record Employee(Guid Id, string Email, string TemporaryPassword);
}
