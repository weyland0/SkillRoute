using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SkillRoute.Api.Http;

namespace SkillRoute.Api.Modules.IdentityAndOrganizations;

internal static class IdentityModule
{
    internal const string LimitAuthRequests = "auth-requests";
    internal const string OrganizationAccess = "organization-access";
    internal const string ManagerAccess = "manager-access";

    internal const string EmployeeAccess = "employee-simulator";
    internal static void AddIdentityAndOrganizations(this IServiceCollection services, IConfiguration configuration)
    {
        var requestsPerMinute = configuration.GetValue("Authentication:RequestsPerMinute", 40);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestsPerMinute);
        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("SkillRoute"),
                postgres => postgres.MigrationsHistoryTable("__SkillRouteIdentityMigrations")));
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AuthenticatedUser>();
        services.AddScoped<IdentityAccounts>();
        services.AddScoped<OrganizationUsers>();
        services.AddScoped<EmployeeReportReader>();
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 12;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddEntityFrameworkStores<IdentityDbContext>()
            .AddSignInManager();
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "__Host-SkillRoute.Session";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                var user = context.HttpContext.RequestServices.GetRequiredService<AuthenticatedUser>().User;
                return user is { MustChangePassword: true }
                    ? ApiProblems.Error(403, "password_change_required", "Change your temporary password first.")
                        .ExecuteAsync(context.HttpContext)
                    : ApiProblems.Error(403, "forbidden", "Access denied.").ExecuteAsync(context.HttpContext);
            };
            options.Events.OnValidatePrincipal = async context =>
            {
                var signIn = context.HttpContext.RequestServices.GetRequiredService<SignInManager<ApplicationUser>>();
                var user = await signIn.ValidateSecurityStampAsync(context.Principal);
                if (user is not { IsActive: true })
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                    return;
                }

                context.HttpContext.RequestServices.GetRequiredService<AuthenticatedUser>().User = user;
            };
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-Token";
            options.SuppressReadingTokenFromFormBody = true;
            options.Cookie.Name = "__Host-SkillRoute.Csrf";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddAuthorizationBuilder()
            .AddPolicy(OrganizationAccess, policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
                context.Resource is HttpContext http &&
                http.RequestServices.GetRequiredService<AuthenticatedUser>().User is { MustChangePassword: false }))
            .AddPolicy(EmployeeAccess, policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
                context.Resource is HttpContext http && http.RequestServices.GetRequiredService<AuthenticatedUser>().User is { MustChangePassword: false, Role: UserRole.Employee }))
            .AddPolicy(ManagerAccess, policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
                context.Resource is HttpContext http &&
                http.RequestServices.GetRequiredService<AuthenticatedUser>().User is
                    { MustChangePassword: false, Role: UserRole.Manager }));
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(LimitAuthRequests, context =>
                RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = requestsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
            options.OnRejected = async (rejection, _) =>
            {
                if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                {
                    rejection.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retry.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                await ApiProblems.Error(429, "too_many_attempts", "Try again later.").ExecuteAsync(rejection.HttpContext);
            };
        });
    }
}

internal sealed class AuthenticatedUser
{
    internal ApplicationUser? User { get; set; }
    internal ApplicationUser Require() => User ?? throw new InvalidOperationException("No authenticated user.");
}

internal sealed class ValidateAntiforgery(IAntiforgery antiforgery) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsPost(method) || HttpMethods.IsPatch(method) ||
            HttpMethods.IsPut(method) || HttpMethods.IsDelete(method))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context.HttpContext);
            }
            catch (AntiforgeryValidationException)
            {
                return ApiProblems.Error(403, "csrf_invalid", "The security token is missing or expired.");
            }
        }

        return await next(context);
    }
}
