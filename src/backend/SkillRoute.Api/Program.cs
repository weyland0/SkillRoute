using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using SkillRoute.Api.Http;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.KnowledgeBase;
using SkillRoute.Api.Modules.LearningDesigner;
using SkillRoute.Api.Modules.LearningAndAssessment;
using SkillRoute.Api.Modules.SalesSimulator;
using SkillRoute.Api.Modules.Reporting;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("SkillRoute");
if (builder.Environment.IsDevelopment() && builder.Configuration["DataProtection:KeyDirectory"] is { Length: > 0 } keyDirectory)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
}

builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblems.Customize);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddOpenApi(options =>
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "SkillRoute API";
        document.Info.Version = "Stage 6";
        return Task.CompletedTask;
    }));
builder.Services.AddIdentityAndOrganizations(builder.Configuration);
builder.Services.AddKnowledgeBase(builder.Configuration);
builder.Services.AddAiIntegration();
builder.Services.AddLearningDesigner(builder.Configuration);
builder.Services.AddLearningCoach(builder.Configuration);
builder.Services.AddSalesSimulator(builder.Configuration);
builder.Services.AddReporting();

var app = builder.Build();

if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("LocalHttpsProxy"))
{
    var forwarding = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto };
    forwarding.KnownIPNetworks.Clear();
    forwarding.KnownProxies.Clear();
    forwarding.KnownProxies.Add(IPAddress.Loopback);
    forwarding.KnownProxies.Add(IPAddress.IPv6Loopback);
    app.UseForwardedHeaders(forwarding);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
    }

    await next();
});
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/api/health", () => TypedResults.Ok(new { status = "ok" }))
    .WithName("Health");
app.MapIdentityAndOrganizations();
app.MapKnowledgeBase();
app.MapLearningDesigner();
app.MapLearningCoach();
app.MapSalesSimulator();
app.MapReporting();

app.Run();

public partial class Program;
