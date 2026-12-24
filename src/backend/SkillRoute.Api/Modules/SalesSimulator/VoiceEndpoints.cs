using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using SkillRoute.Api.Http;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
namespace SkillRoute.Api.Modules.SalesSimulator;

internal static class VoiceEndpoints
{
    internal const string Slots="speech-slots";
    internal const string Rate="speech-requests";
    internal static void MapVoice(this WebApplication app)
    {
        var own=app.MapGroup("/api/simulator").RequireAuthorization(IdentityModule.EmployeeAccess).WithTags("Sales Simulator")
            .AddEndpointFilter<ValidateAntiforgery>().AddEndpointFilter(async(c,next)=> {
                try{return await next(c);}
                catch(SimulationError e){return ApiProblems.Error(e.Status,e.Code,e.Message);}
                catch(LlmFailure e){if(e.RetryAfter is {} r)c.HttpContext.Response.Headers.RetryAfter=r.ToString(System.Globalization.CultureInfo.InvariantCulture);return ApiProblems.Error(e.Status,e.Code,"Speech recognition failed. Retry or use text input.");}
            });
        own.MapGet("/voice-settings",(IOptions<SpeechOptions> options,IOptions<AiOptions> ai)=>new {
            options.Value.MaxAudioBytes,options.Value.MinSeconds,options.Value.MaxSeconds,mimeTypes=RecordedAudio.MimeTypes,provider=ai.Value.Provider
        }).WithName("GetVoiceSettings");
        own.MapPost("/sessions/{id:guid}/transcriptions",Transcribe).RequireRateLimiting(Rate).WithName("TranscribeSalesMessage")
            .Accepts<TranscriptionUpload>("multipart/form-data").Produces<Transcription>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(413).ProducesProblem(415).ProducesProblem(422).ProducesProblem(429).ProducesProblem(502).ProducesProblem(503).ProducesProblem(504);
    }
    private sealed class TranscriptionUpload { public IFormFile File { get; set; } = null!; }
    private static async Task<IResult> Transcribe(Guid id,HttpContext context,AuthenticatedUser account,SalesSimulations sessions,
        IAudioTranscriptionService speech,IOptions<SpeechOptions> options,IOptions<AiOptions> ai,
        [FromKeyedServices(Slots)] SemaphoreSlim slots,CancellationToken token)
    {
        var actor=Profile.From(account.Require());
        await sessions.EnsureCanTranscribe(actor,id,token); // Before reading any audio or calling provider.
        if(!await slots.WaitAsync(0,token))throw new SimulationError(429,"speech_busy","Speech processing is busy.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(ai.Value.TimeoutSeconds+20));
        try {
            var audio=await Read(context,options.Value,deadline.Token);
            var result=await speech.TranscribeAsync(audio,deadline.Token);
            if(string.IsNullOrWhiteSpace(result.Text))throw new SimulationError(422,"empty_transcription","No intelligible speech detected.");
            await sessions.EnsureCanTranscribe(actor,id,deadline.Token); // Completion/limits may change while STT runs.
            return TypedResults.Ok(result with {Text=result.Text.Trim(),Language="ru"});
        } catch(OperationCanceledException) when(!token.IsCancellationRequested) {throw new LlmFailure(504,"ai_timeout","Audio processing timed out.");}
        finally {slots.Release();}
    }
    private static async Task<AudioInput> Read(HttpContext context,SpeechOptions options,CancellationToken token)
    {
        if(!MediaTypeHeaderValue.TryParse(context.Request.ContentType,out var type) || !type.MediaType.Equals("multipart/form-data",StringComparison.OrdinalIgnoreCase))throw Multipart();
        var boundary=HeaderUtilities.RemoveQuotes(type.Boundary).Value;
        if(string.IsNullOrWhiteSpace(boundary) || boundary.Length>70)throw Multipart();
        var max=options.MaxAudioBytes+64*1024L;
        if(context.Request.ContentLength>max)throw new SimulationError(413,"audio_too_large","Audio request exceeds the byte limit.");
        var feature=context.Features.Get<IHttpMaxRequestBodySizeFeature>();if(feature is {IsReadOnly:false})feature.MaxRequestBodySize=max;
        try {
            var multipart=new MultipartReader(boundary,context.Request.Body){HeadersCountLimit=8,HeadersLengthLimit=4096,BodyLengthLimit=options.MaxAudioBytes+1L};
            var section=await multipart.ReadNextSectionAsync(token)??throw Multipart();
            if(!ContentDispositionHeaderValue.TryParse(section.ContentDisposition,out var disposition) || !disposition.IsFileDisposition() || HeaderUtilities.RemoveQuotes(disposition.Name)!="file")throw Multipart();
            var name=HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue?disposition.FileNameStar:disposition.FileName).Value??throw Multipart();
            if(name.Length>180)throw Multipart();
            using var memory=new MemoryStream();var buffer=new byte[16384];int read;
            while((read=await section.Body.ReadAsync(buffer,token))>0){if(memory.Length+read>options.MaxAudioBytes)throw new SimulationError(413,"audio_too_large","Audio exceeds the byte limit.");await memory.WriteAsync(buffer.AsMemory(0,read),token);}
            if(await multipart.ReadNextSectionAsync(token)!=null)throw Multipart();
            return RecordedAudio.Validate(memory.ToArray(),section.ContentType,name,options);
        } catch(InvalidDataException) {throw Multipart();}
        catch(BadHttpRequestException e) when(e.StatusCode==413){throw new SimulationError(413,"audio_too_large","Audio request exceeds the byte limit.");}
        catch(IOException){throw Multipart();}
    }
    private static SimulationError Multipart()=>new(400,"invalid_audio_multipart","Send one audio file in multipart field file.");
}
