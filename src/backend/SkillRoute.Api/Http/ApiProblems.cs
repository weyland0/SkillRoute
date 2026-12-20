using Microsoft.AspNetCore.Mvc;

namespace SkillRoute.Api.Http;

internal static class ApiProblems
{
    internal static void Customize(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        problem.Extensions.TryAdd("traceId", context.HttpContext.TraceIdentifier);
        problem.Extensions.TryAdd("code", problem.Status switch
        {
            400 => "invalid_request",
            401 => "unauthenticated",
            403 => "forbidden",
            404 => "not_found",
            405 => "method_not_allowed",
            415 => "unsupported_media_type",
            429 => "too_many_attempts",
            _ => "internal_error"
        });
    }

    internal static IResult Error(int status, string code, string title) =>
        TypedResults.Problem(statusCode: status, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    internal static IResult Invalid(Dictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(errors,
            extensions: new Dictionary<string, object?> { ["code"] = "invalid_request" });
}
