using Microsoft.EntityFrameworkCore;
namespace SkillRoute.Api.Modules.IdentityAndOrganizations;
internal sealed record ReportEmployee(Guid Id,string FirstName,string LastName,string Email,bool IsActive,string OrganizationName);
internal sealed record ReportEmployeePage(ReportEmployee[] Items,int? NextOffset);
internal sealed class EmployeeReportReader(IdentityDbContext db)
{
    private IQueryable<ApplicationUser> Staff(Guid org)=>db.Users.AsNoTracking().Where(u=>u.OrganizationId==org && u.Role==UserRole.Employee);
    internal Task<int> CountAsync(Guid org,Guid? employee,CancellationToken t)=>Staff(org).Where(u=>employee==null || u.Id==employee).CountAsync(t);
    internal async Task<ReportEmployeePage> PageAsync(Guid org,Guid? employee,int offset,int limit,CancellationToken t)
    {
        var name=await db.Organizations.AsNoTracking().Where(o=>o.Id==org).Select(o=>o.Name).SingleAsync(t);
        var rows=await Staff(org).Where(u=>employee==null || u.Id==employee).OrderBy(u=>u.LastName).ThenBy(u=>u.FirstName).ThenBy(u=>u.Id)
            .Skip(offset).Take(limit+1).Select(u=>new ReportEmployee(u.Id,u.FirstName,u.LastName,u.Email!,u.IsActive,name)).ToArrayAsync(t);
        return new(rows.Take(limit).ToArray(),rows.Length>limit?offset+limit:null);
    }
    internal async Task<ReportEmployee?> GetAsync(Guid org,Guid id,CancellationToken t)=>
        (await PageAsync(org,id,0,1,t)).Items.SingleOrDefault();
}
