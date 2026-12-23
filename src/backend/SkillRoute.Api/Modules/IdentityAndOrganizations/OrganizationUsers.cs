using Microsoft.EntityFrameworkCore;
namespace SkillRoute.Api.Modules.IdentityAndOrganizations;

internal sealed record OrganizationUser(Guid Id, string DisplayName, UserRole Role, bool IsActive);
internal sealed class OrganizationUsers(IdentityDbContext db)
{
    internal Task<OrganizationUser[]> GetUsersAsync(Guid organizationId, Guid[] ids, CancellationToken token) =>
        db.Users.AsNoTracking().Where(u => u.OrganizationId == organizationId && ids.Contains(u.Id))
            .Select(u => new OrganizationUser(u.Id, u.FirstName + " " + u.LastName, u.Role, u.IsActive)).ToArrayAsync(token);
}
