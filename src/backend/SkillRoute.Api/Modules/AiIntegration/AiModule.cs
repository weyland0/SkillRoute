using Microsoft.Extensions.Options;

namespace SkillRoute.Api.Modules.AiIntegration;

internal static class AiModule
{
    internal static void AddAiIntegration(this IServiceCollection services)
    {
        services.AddOptions<AiOptions>().BindConfiguration("Ai")
            .Validate(options => options.Provider is "Fake" or "Groq" &&
                options.Models.Primary.Length is > 0 and <= 120 && options.Models.Dialogue.Length is > 0 and <= 120 &&
                Uri.TryCreate(options.Groq.BaseUrl, UriKind.Absolute, out var url) &&
                url.Scheme == "https" && url.UserInfo.Length == 0 && url.Query.Length == 0 && url.Fragment.Length == 0 &&
                options.MaxOutputTokens is >= 256 and <= 8192 &&
                options.TimeoutSeconds is > 0 and <= 120 && options.MaxAttempts is > 0 and <= 3 &&
                options.MaxRetryDelaySeconds is >= 1 and <= 15, "Invalid Ai configuration.")
            .ValidateOnStart();
        services.AddHttpClient<GroqLlmClient>((provider, http) =>
            {
                var options = provider.GetRequiredService<IOptions<AiOptions>>().Value;
                http.BaseAddress = new Uri(options.Groq.BaseUrl.TrimEnd('/') + "/");
                http.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddOptions<SpeechOptions>().BindConfiguration("Speech")
            .Validate(o=>o.MaxAudioBytes is >0 and <=10485760 && o.MinSeconds>=.5 && o.MaxSeconds<=45 && o.MaxSeconds>o.MinSeconds &&
                o.Model.Length is >0 and <=120 && o.RequestsPerMinute is >0 and <=60 && o.ConcurrentRequests is >0 and <=8,"Invalid Speech configuration.").ValidateOnStart();
        services.AddHttpClient<GroqAudioTranscriptionService>((provider,http)=>{
            http.BaseAddress=new Uri(provider.GetRequiredService<IOptions<AiOptions>>().Value.Groq.BaseUrl.TrimEnd('/')+"/");http.Timeout=Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler {AllowAutoRedirect=false}).RemoveAllLoggers();
        services.AddSingleton<FakeAudioTranscriptionService>();
        services.AddScoped<IAudioTranscriptionService>(provider=>provider.GetRequiredService<IOptions<AiOptions>>().Value.Provider=="Groq"
            ? provider.GetRequiredService<GroqAudioTranscriptionService>() : provider.GetRequiredService<FakeAudioTranscriptionService>());
        services.AddSingleton<FakeLlmClient>();
        services.AddScoped<ILlmClient>(provider =>
            provider.GetRequiredService<IOptions<AiOptions>>().Value.Provider == "Groq"
                ? provider.GetRequiredService<GroqLlmClient>()
                : provider.GetRequiredService<FakeLlmClient>());
    }
}
