using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillRoute.Api.Modules.AiIntegration;
using static SkillRoute.IntegrationTests.TestAccounts;
namespace SkillRoute.IntegrationTests;
[Collection("PostgreSQL schema")]
public sealed class VoiceTests(PostgresApplication app):IClassFixture<PostgresApplication>
{
    private async Task<(HttpClient Manager,HttpClient Employee,Guid Session)> Ready()
    {
        var manager=app.Browser();await Register(manager);var(e,_)=await new TestAccounts(app).Employee(manager);
        var scenario=await Ok(await Write(manager,"/api/simulator/scenarios",new {documentIds=Array.Empty<Guid>(),title="Голосовая практика",description="Покупка CRM",employeeGoal="Уточнить потребность",customerRole="Директор",customerBehavior="Скепсис",customerNeeds="CRM",situation="Выбирает продукт",objections=new[]{"Цена"},openingMessage="Здравствуйте"}),HttpStatusCode.Created);
        var id=scenario["id"]!.GetValue<Guid>();await Ok(await Write(manager,$"/api/simulator/scenarios/{id}/activate",new {version=1}));var session=await Ok(await Write(e,"/api/simulator/sessions",new {scenarioId=id,requestId=Guid.NewGuid()}),HttpStatusCode.Created);
        return(manager,e,session["id"]!.GetValue<Guid>());
    }
    private static async Task<HttpResponseMessage> Transcribe(HttpClient client,Guid id,byte[]? audio=null,string mime="audio/ogg",string file="recording.ogg",bool csrf=true)
    {
        var form=new MultipartFormDataContent();var content=new ByteArrayContent(audio??AudioFixture.Ogg());content.Headers.ContentType=MediaTypeHeaderValue.Parse(mime);form.Add(content,"file",file);
        using var request=new HttpRequestMessage(HttpMethod.Post,$"/api/simulator/sessions/{id}/transcriptions"){Content=form};
        if(csrf){var token=await client.GetFromJsonAsync<JsonNode>("/api/auth/csrf-token");request.Headers.Add("X-CSRF-Token",token!["csrfToken"]!.GetValue<string>());}
        return await client.SendAsync(request);
    }
    [PostgresFact] public async Task FakeTranscriptDoesNotCreateMessagesAndUsesTheExistingSendAndEvaluation()
    {
        var f=await Ready();using var manager=f.Manager;using var employee=f.Employee;
        var settings=await Ok(await employee.GetAsync("/api/simulator/voice-settings"));Assert.Equal(45,settings["maxSeconds"]!.GetValue<double>());Assert.Equal("Fake",settings["provider"]!.GetValue<string>());
        var transcript=await Ok(await Transcribe(employee,f.Session));Assert.Equal("ru",transcript["language"]!.GetValue<string>());var text=transcript["text"]!.GetValue<string>();Assert.NotEmpty(text);
        var saved=await Ok(await employee.GetAsync($"/api/simulator/sessions/{f.Session}"));Assert.Single(saved["messages"]!.AsArray());
        var key=Guid.NewGuid();foreach(var _ in Enumerable.Range(0,2))await Ok(await Write(employee,$"/api/simulator/sessions/{f.Session}/messages",new {clientMessageId=key,text}));
        saved=await Ok(await employee.GetAsync($"/api/simulator/sessions/{f.Session}"));Assert.Equal(3,saved["messages"]!.AsArray().Count);Assert.Equal(text,saved["messages"]![1]!["content"]!.GetValue<string>());
        var done=await Ok(await Write(employee,$"/api/simulator/sessions/{f.Session}/complete",new{}));Assert.Equal(5,done["evaluation"]!["result"]!["criteria"]!.AsArray().Count);Assert.Contains(2,done["evaluation"]!["result"]!["criteria"]![0]!["evidenceMessageNumbers"]!.AsArray().Select(x=>x!.GetValue<int>()));
        Assert.Equal(HttpStatusCode.Conflict,(await Transcribe(employee,f.Session)).StatusCode);await Ok(await manager.GetAsync($"/api/simulator/sessions/{f.Session}"));
    }
    [PostgresFact] public async Task AuthenticationRoleOwnerOrganizationAndCsrfAreCheckedBeforeAudio()
    {
        var f=await Ready();using var manager=f.Manager;using var employee=f.Employee;using var anonymous=app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized,(await Transcribe(anonymous,f.Session,[],csrf:false)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Transcribe(manager,f.Session,[])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Transcribe(employee,f.Session,[],csrf:false)).StatusCode);
        var(c,_)=await new TestAccounts(app).Employee(manager);using var colleague=c;Assert.Equal(HttpStatusCode.NotFound,(await Transcribe(colleague,f.Session,[])).StatusCode);
        using var otherManager=app.Browser();await Register(otherManager);var(o,_)=await new TestAccounts(app).Employee(otherManager);using var other=o;Assert.Equal(HttpStatusCode.NotFound,(await Transcribe(other,f.Session,[])).StatusCode);
    }
    [PostgresFact] public async Task InvalidRecordingsDoNotAffectTheTextHistory()
    {
        var f=await Ready();using var manager=f.Manager;using var employee=f.Employee;
        Assert.Equal(HttpStatusCode.UnprocessableEntity,(await Transcribe(employee,f.Session,[])).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,(await Transcribe(employee,f.Session,"not audio"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType,(await Transcribe(employee,f.Session,mime:"audio/mpeg",file:"audio.mp3")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,(await Transcribe(employee,f.Session,AudioFixture.Ogg(46))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,(await Transcribe(employee,f.Session,new byte[10*1024*1024+1])).StatusCode);
        var saved=await Ok(await employee.GetAsync($"/api/simulator/sessions/{f.Session}"));Assert.Single(saved["messages"]!.AsArray());
        await Ok(await Write(employee,$"/api/simulator/sessions/{f.Session}/messages",new {clientMessageId=Guid.NewGuid(),text="Продолжим текстом"}));
    }
    [PostgresFact] public async Task TranscriptionFailureIsSafeAndCanBeRetriedWithoutAChatTurn()
    {
        var f=await Ready();using var manager=f.Manager;using var employee=f.Employee;
        using var failed=app.WithWebHostBuilder(b=>b.ConfigureServices(s=>s.Replace(ServiceDescriptor.Singleton<IAudioTranscriptionService>(new Fault()))));
        using var client=failed.CreateClient(new WebApplicationFactoryClientOptions{BaseAddress=new Uri("https://localhost"),HandleCookies=true});
        var profile=await employee.GetFromJsonAsync<JsonNode>("/api/auth/me");await Ok(await Write(client,"/api/auth/login",new {email=profile!["email"]!.GetValue<string>(),password="Example!Password945"}));
        var error=await Transcribe(client,f.Session);Assert.Equal(HttpStatusCode.TooManyRequests,error.StatusCode);Assert.Equal(TimeSpan.FromSeconds(30),error.Headers.RetryAfter!.Delta);Assert.DoesNotContain("private",await error.Content.ReadAsStringAsync());
        Assert.Single((await Ok(await employee.GetAsync($"/api/simulator/sessions/{f.Session}")))["messages"]!.AsArray());await Ok(await Transcribe(employee,f.Session));
    }
    [PostgresFact] public async Task MessageQuotaAlsoAppliesBeforeSpeechRecognition()
    {
        var f=await Ready();using var manager=f.Manager;using var employee=f.Employee;
        for(var i=0;i<8;i++)await Ok(await Write(employee,$"/api/simulator/sessions/{f.Session}/messages",new {clientMessageId=Guid.NewGuid(),text="Уточните задачу"}));
        Assert.Equal(HttpStatusCode.Conflict,(await Transcribe(employee,f.Session)).StatusCode);
    }
    [PostgresFact] public async Task SpeechRequestsHaveTheirOwnPerEmployeeRateLimit()
    {
        var f=await Ready();using var manager=f.Manager;using var employee=f.Employee;
        using var limited=app.WithWebHostBuilder(b=>b.UseSetting("Speech:RequestsPerMinute","1"));
        using var client=limited.CreateClient(new WebApplicationFactoryClientOptions{BaseAddress=new Uri("https://localhost"),HandleCookies=true});
        var profile=await employee.GetFromJsonAsync<JsonNode>("/api/auth/me");await Ok(await Write(client,"/api/auth/login",new {email=profile!["email"]!.GetValue<string>(),password="Example!Password945"}));
        await Ok(await Transcribe(client,f.Session));Assert.Equal(HttpStatusCode.TooManyRequests,(await Transcribe(client,f.Session)).StatusCode);
    }
    [PostgresFact] public async Task SessionClosedWhileRecognizingCannotReceiveATranscriptOrTurn()
    {
        var f=await Ready();using var manager=f.Manager;using var employee=f.Employee;var block=new Blocking();
        using var delayed=app.WithWebHostBuilder(b=>b.ConfigureServices(s=>s.Replace(ServiceDescriptor.Singleton<IAudioTranscriptionService>(block))));
        using var client=delayed.CreateClient(new WebApplicationFactoryClientOptions{BaseAddress=new Uri("https://localhost"),HandleCookies=true});
        var profile=await employee.GetFromJsonAsync<JsonNode>("/api/auth/me");await Ok(await Write(client,"/api/auth/login",new {email=profile!["email"]!.GetValue<string>(),password="Example!Password945"}));
        var pending=Transcribe(client,f.Session);await block.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Ok(await Write(employee,$"/api/simulator/sessions/{f.Session}/messages",new {clientMessageId=Guid.NewGuid(),text="Согласуем следующий шаг"}));await Ok(await Write(employee,$"/api/simulator/sessions/{f.Session}/complete",new{}));
        block.Release.SetResult();Assert.Equal(HttpStatusCode.Conflict,(await pending).StatusCode);Assert.Equal(3,(await Ok(await employee.GetAsync($"/api/simulator/sessions/{f.Session}")))["messages"]!.AsArray().Count);
    }
    private sealed class Blocking:IAudioTranscriptionService {
        internal TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously),Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<Transcription> TranscribeAsync(AudioInput input,CancellationToken t){Started.TrySetResult();await Release.Task.WaitAsync(t);return new("Поздняя расшифровка");}
    }
    private sealed class Fault:IAudioTranscriptionService {public Task<Transcription> TranscribeAsync(AudioInput input,CancellationToken t)=>throw new LlmFailure(429,"ai_rate_limited","private error",30);}
}
