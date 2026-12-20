using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SkillRoute.Api.Http;

namespace SkillRoute.Api.Modules.IdentityAndOrganizations;

internal interface IIdentityRequest;

internal sealed record RegisterRequest(
    [property: Required, StringLength(160)] string OrganizationName,
    [property: Required, StringLength(80)] string FirstName,
    [property: Required, StringLength(80)] string LastName,
    [property: Required, EmailAddress, StringLength(254)] string Email,
    [property: Required, StringLength(128, MinimumLength = 12)] string Password) : IIdentityRequest;

internal sealed record LoginRequest(
    [property: Required, EmailAddress, StringLength(254)] string Email,
    [property: Required, StringLength(128)] string Password) : IIdentityRequest;

internal sealed record ChangePasswordRequest(
    [property: Required, StringLength(128)] string CurrentPassword,
    [property: Required, StringLength(128, MinimumLength = 12)] string NewPassword) : IIdentityRequest;

internal sealed record CreateEmployeeRequest(
    [property: Required, StringLength(80)] string FirstName,
    [property: Required, StringLength(80)] string LastName,
    [property: Required, EmailAddress, StringLength(254)] string Email) : IIdentityRequest;

internal sealed record ChangeEmployeeAccessRequest([property: Required] bool? IsActive) : IIdentityRequest;
internal sealed record Profile(Guid Id, Guid OrganizationId, string Email, string FirstName, string LastName,
    UserRole Role, bool MustChangePassword, DateTimeOffset CreatedAtUtc)
{
    internal static Profile From(ApplicationUser user) => new(user.Id, user.OrganizationId, user.Email!,
        user.FirstName, user.LastName, user.Role, user.MustChangePassword, user.CreatedAtUtc);
}

internal sealed record OrganizationView(Guid Id, string Name, DateTimeOffset CreatedAtUtc);
internal sealed record EmployeeView(Guid Id, string Email, string FirstName, string LastName, bool IsActive,
    bool MustChangePassword, DateTimeOffset CreatedAtUtc)
{
    internal static EmployeeView From(ApplicationUser user) => new(user.Id, user.Email!, user.FirstName,
        user.LastName, user.IsActive, user.MustChangePassword, user.CreatedAtUtc);
}

internal sealed record CreatedEmployee(EmployeeView Employee, string TemporaryPassword);
internal sealed record EmployeePage(IReadOnlyList<EmployeeView> Items, int? NextOffset);
internal sealed record CsrfTokenResponse(string CsrfToken);

internal sealed class IdentityRequestValidation : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.Arguments.OfType<IIdentityRequest>().SingleOrDefault();
        if (request is not null)
        {
            var failures = new List<ValidationResult>();
            if (!Validator.TryValidateObject(request, new ValidationContext(request), failures, validateAllProperties: true))
            {
                var errors = failures.SelectMany(failure => failure.MemberNames.Select(member => new
                    {
                        Member = JsonNamingPolicy.CamelCase.ConvertName(member),
                        Message = failure.ErrorMessage ?? "Invalid value."
                    }))
                    .GroupBy(failure => failure.Member)
                    .ToDictionary(group => group.Key, group => group.Select(failure => failure.Message).ToArray());
                return ApiProblems.Invalid(errors);
            }
        }

        return await next(context);
    }
}
