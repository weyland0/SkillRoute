using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SkillRoute.Api.Modules.IdentityAndOrganizations;

internal sealed class IdentityAccounts(IdentityDbContext db, UserManager<ApplicationUser> users, TimeProvider time,
    ILogger<IdentityAccounts> logger)
{
    internal async Task<(IdentityResult Result, ApplicationUser User)> RegisterAsync(RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = request.OrganizationName.Trim(),
            CreatedAtUtc = time.GetUtcNow()
        };
        var manager = NewUser(request.FirstName, request.LastName, request.Email, organization.Id, UserRole.Manager);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Organizations.Add(organization);
        await db.SaveChangesAsync(cancellationToken);
        var result = await CreateUserAsync(manager, request.Password);
        if (result.Succeeded)
        {
            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("Organization {OrganizationId} registered with manager {ManagerId}", organization.Id, manager.Id);
        }

        return (result, manager);
    }

    internal async Task<(IdentityResult Result, ApplicationUser Employee, string Password)> CreateEmployeeAsync(
        CreateEmployeeRequest request, Guid organizationId)
    {
        var employee = NewUser(request.FirstName, request.LastName, request.Email, organizationId, UserRole.Employee);
        employee.MustChangePassword = true;
        var temporaryPassword = TemporaryPasswords.Create();
        var result = await CreateUserAsync(employee, temporaryPassword);
        if (result.Succeeded)
        {
            logger.LogInformation("Employee {EmployeeId} created in organization {OrganizationId}", employee.Id, organizationId);
        }

        return (result, employee, temporaryPassword);
    }

    internal IQueryable<ApplicationUser> Employees(Guid organizationId) =>
        db.Users.Where(user => user.OrganizationId == organizationId && user.Role == UserRole.Employee);

    private ApplicationUser NewUser(string firstName, string lastName, string email, Guid organizationId, UserRole role) =>
        new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            FirstName = firstName.Trim(),
            LastName = lastName.Trim(),
            UserName = email.Trim(),
            Email = email.Trim(),
            Role = role,
            CreatedAtUtc = time.GetUtcNow()
        };

    private async Task<IdentityResult> CreateUserAsync(ApplicationUser user, string password)
    {
        try
        {
            return await users.CreateAsync(user, password);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "EmailIndex" or "UserNameIndex" })
        {
            return IdentityResult.Failed(new IdentityErrorDescriber().DuplicateEmail(user.Email!));
        }
    }
}
