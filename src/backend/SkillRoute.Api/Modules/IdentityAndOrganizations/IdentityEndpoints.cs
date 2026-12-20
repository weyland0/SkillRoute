using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SkillRoute.Api.Http;

namespace SkillRoute.Api.Modules.IdentityAndOrganizations;

internal static class IdentityEndpoints
{
    internal static void MapIdentityAndOrganizations(this WebApplication app)
    {
        var api = app.MapGroup("/api")
            .AddEndpointFilter<ValidateAntiforgery>()
            .AddEndpointFilter<IdentityRequestValidation>();
        var auth = api.MapGroup("/auth").WithTags("Authentication");
        auth.MapGet("/csrf-token", (IAntiforgery antiforgery, HttpContext context) =>
                TypedResults.Ok(new CsrfTokenResponse(antiforgery.GetAndStoreTokens(context).RequestToken!)))
            .WithName("GetCsrfToken");
        auth.MapPost("/register", Register).WithName("RegisterOrganization").RequireRateLimiting(IdentityModule.LimitAuthRequests)
            .Produces<Profile>(201).ProducesValidationProblem().ProducesProblem(403).ProducesProblem(409).ProducesProblem(429);
        auth.MapPost("/login", Login).WithName("Login").RequireRateLimiting(IdentityModule.LimitAuthRequests)
            .Produces<Profile>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(429);
        auth.MapPost("/logout", Logout).WithName("Logout").RequireAuthorization()
            .Produces(204).ProducesProblem(401).ProducesProblem(403);
        auth.MapGet("/me", (AuthenticatedUser current) => TypedResults.Ok(Profile.From(current.Require())))
            .WithName("GetProfile").RequireAuthorization().ProducesProblem(401);
        auth.MapPost("/change-password", ChangePassword).WithName("ChangePassword").RequireAuthorization()
            .RequireRateLimiting(IdentityModule.LimitAuthRequests)
            .Produces<Profile>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(429);

        api.MapGet("/organization", GetOrganization).WithName("GetOrganization").WithTags("Organizations")
            .RequireAuthorization(IdentityModule.OrganizationAccess)
            .Produces<OrganizationView>().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);

        var employees = api.MapGroup("/employees").WithTags("Employees").RequireAuthorization(IdentityModule.ManagerAccess);
        employees.MapGet("", ListEmployees).WithName("ListEmployees")
            .Produces<EmployeePage>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403);
        employees.MapPost("", CreateEmployee).WithName("CreateEmployee").Produces<CreatedEmployee>(201)
            .ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(409);
        employees.MapGet("/{id:guid}", GetEmployee).WithName("GetEmployee")
            .Produces<EmployeeView>().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        employees.MapPatch("/{id:guid}/access", ChangeEmployeeAccess).WithName("ChangeEmployeeAccess").Produces<EmployeeView>()
            .ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
    }

    private static async Task<IResult> Register(RegisterRequest request, IdentityAccounts accounts, CancellationToken cancellationToken)
    {
        var (result, manager) = await accounts.RegisterAsync(request, cancellationToken);
        return result.Succeeded ? TypedResults.Created("/api/auth/me", Profile.From(manager)) : IdentityError(result, "password");
    }

    private static async Task<IResult> Login(LoginRequest request, UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is not { IsActive: true } ||
            !(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
        {
            return ApiProblems.Error(401, "invalid_credentials", "Email or password is incorrect.");
        }

        await signIn.SignInAsync(user, isPersistent: false);
        return TypedResults.Ok(Profile.From(user));
    }

    private static async Task<IResult> Logout(SignInManager<ApplicationUser> signIn)
    {
        await signIn.SignOutAsync();
        return TypedResults.NoContent();
    }

    private static async Task<IResult> ChangePassword(ChangePasswordRequest request, AuthenticatedUser current,
        UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn)
    {
        if (string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            return ApiProblems.Invalid(new() { ["newPassword"] = ["Choose a password different from your current password."] });
        }

        var user = current.Require();
        user.MustChangePassword = false;
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return IdentityError(result, "newPassword");
        }

        await signIn.RefreshSignInAsync(user);
        return TypedResults.Ok(Profile.From(user));
    }

    private static async Task<IResult> GetOrganization(AuthenticatedUser current, IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        var organizationId = current.Require().OrganizationId;
        var organization = await db.Organizations.AsNoTracking().Where(item => item.Id == organizationId)
            .Select(item => new OrganizationView(item.Id, item.Name, item.CreatedAtUtc))
            .SingleOrDefaultAsync(cancellationToken);
        return organization is null ? Missing() : TypedResults.Ok(organization);
    }

    private static async Task<IResult> ListEmployees(IdentityAccounts accounts, AuthenticatedUser current,
        CancellationToken cancellationToken, int offset = 0, int limit = 30)
    {
        if (offset is < 0 or > 1_000_000 || limit is < 1 or > 100)
        {
            return ApiProblems.Invalid(new() { ["page"] = ["Offset must be 0–1,000,000 and limit 1–100."] });
        }

        var users = await accounts.Employees(current.Require().OrganizationId).AsNoTracking()
            .OrderBy(user => user.LastName).ThenBy(user => user.FirstName).ThenBy(user => user.Id)
            .Skip(offset).Take(limit + 1).ToListAsync(cancellationToken);
        return TypedResults.Ok(new EmployeePage(users.Take(limit).Select(EmployeeView.From).ToArray(),
            users.Count > limit ? offset + limit : null));
    }

    private static async Task<IResult> CreateEmployee(CreateEmployeeRequest request, IdentityAccounts accounts,
        AuthenticatedUser current)
    {
        var (result, employee, password) = await accounts.CreateEmployeeAsync(request, current.Require().OrganizationId);
        return result.Succeeded
            ? TypedResults.Created($"/api/employees/{employee.Id}", new CreatedEmployee(EmployeeView.From(employee), password))
            : IdentityError(result, "email");
    }

    private static async Task<IResult> GetEmployee(Guid id, IdentityAccounts accounts, AuthenticatedUser current,
        CancellationToken cancellationToken)
    {
        var employee = await accounts.Employees(current.Require().OrganizationId).AsNoTracking()
            .SingleOrDefaultAsync(user => user.Id == id, cancellationToken);
        return employee is null ? Missing() : TypedResults.Ok(EmployeeView.From(employee));
    }

    private static async Task<IResult> ChangeEmployeeAccess(Guid id, ChangeEmployeeAccessRequest request,
        IdentityAccounts accounts, AuthenticatedUser current, UserManager<ApplicationUser> users,
        CancellationToken cancellationToken)
    {
        var employee = await accounts.Employees(current.Require().OrganizationId)
            .SingleOrDefaultAsync(user => user.Id == id, cancellationToken);
        if (employee is null)
        {
            return Missing();
        }

        if (employee.IsActive != request.IsActive!.Value)
        {
            employee.IsActive = request.IsActive.Value;
            var result = await users.UpdateSecurityStampAsync(employee);
            if (!result.Succeeded)
            {
                return IdentityError(result, "isActive");
            }
        }

        return TypedResults.Ok(EmployeeView.From(employee));
    }

    private static IResult Missing() => ApiProblems.Error(404, "not_found", "Resource not found.");

    private static IResult IdentityError(IdentityResult result, string field)
    {
        var errors = result.Errors.ToArray();
        if (errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
        {
            return ApiProblems.Error(409, "email_exists", "This email address is already registered.");
        }

        if (errors.Any(error => error.Code == "ConcurrencyFailure"))
        {
            return ApiProblems.Error(409, "concurrent_change", "The account was updated by another request.");
        }

        if (errors.Any(error => error.Code == "PasswordMismatch"))
        {
            return ApiProblems.Invalid(new() { ["currentPassword"] = ["The current password is incorrect."] });
        }

        return ApiProblems.Invalid(new() { [field] = errors.Select(error => error.Description).ToArray() });
    }
}
