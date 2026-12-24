using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.KnowledgeBase;
using System.Text;
namespace SkillRoute.Api.Modules.SalesSimulator;

internal sealed record StartSimulation(Guid ScenarioId,Guid RequestId);
internal sealed record SendSimulationMessage(Guid ClientMessageId,string Text);
internal sealed record ScenarioView(Guid Id,Guid[] DocumentIds,string Status,int Version,string Title,string Description,string EmployeeGoal,
    string CustomerRole,string Situation,string CustomerBehavior,string CustomerNeeds,string[] Objections,string OpeningMessage);
internal sealed record AvailableScenario(Guid Id,string Title,string Description,string EmployeeGoal,int RemainingSessions,Guid? ActiveSessionId);
internal sealed record MessageView(Guid Id,int SequenceNumber,string Role,string Content,DateTimeOffset CreatedAtUtc);
internal sealed record EvaluationView(string ModelName,string Provider,int TotalScore,int ScorePercent,DateTimeOffset CreatedAtUtc,EvaluationResult Result);
internal sealed record SessionView(Guid Id,Guid ScenarioId,Guid EmployeeId,string EmployeeName,string Title,string EmployeeGoal,string CustomerRole,
    string Status,DateTimeOffset StartedAtUtc,DateTimeOffset? CompletedAtUtc,string EvaluationStatus,string? EvaluationError,
    int EvaluationAttempts,DateTimeOffset? RetryAfterUtc,int RemainingMessages,int RemainingSessions,int MaxMessageCharacters,int RemainingEvaluationAttempts,string Provider,
    MessageView[] Messages,EvaluationView? Evaluation);
internal sealed record SimulationPage<T>(T[] Items,int? NextOffset);

internal sealed class SalesSimulations(SimulatorDbContext db,ReadyKnowledgeSources documents,
    OrganizationUsers users,SimulationAi llm,IOptions<SimulatorOptions> limits,IOptions<AiOptions> ai,TimeProvider time)
{
    private SimulatorOptions Rules=>limits.Value;
    internal async Task<ScenarioView> SaveScenario(Profile actor,Guid? id,ScenarioInput input,CancellationToken token)
    {
        SimulationRules.ValidateScenario(input);
        _=await DocumentContext(actor.OrganizationId,input.DocumentIds,token);
        var scenario=id is null ? new SimulationScenario {Id=Guid.NewGuid(),OrganizationId=actor.OrganizationId,CreatedByUserId=actor.Id,CreatedAtUtc=time.GetUtcNow()} : await Scenario(actor,id.Value,token);
        if(id is not null && (scenario.Status!="draft" || scenario.Version!=input.Version)) throw Conflict("scenario_state");
        scenario.CustomerNeeds=input.CustomerNeeds.Trim(); scenario.UpdatedAtUtc=time.GetUtcNow();
        foreach(var old in scenario.Documents.Where(d=>!input.DocumentIds.Contains(d.DocumentId)).ToArray()) scenario.Documents.Remove(old);
        for(var index=0;index<input.DocumentIds.Length;index++) {
            var documentId=input.DocumentIds[index];
            var link=scenario.Documents.SingleOrDefault(d=>d.DocumentId==documentId);
            if(link is null) scenario.Documents.Add(new() {OrganizationId=actor.OrganizationId,ScenarioId=scenario.Id,DocumentId=documentId,SortOrder=index});
            else link.SortOrder=index;
        }
        scenario.Title=input.Title.Trim(); scenario.Description=input.Description.Trim(); scenario.EmployeeGoal=input.EmployeeGoal.Trim();
        scenario.CustomerRole=input.CustomerRole.Trim(); scenario.Situation=input.Situation.Trim(); scenario.CustomerBehavior=input.CustomerBehavior.Trim();
        scenario.Objections=input.Objections.Select(x=>x.Trim()).ToArray(); scenario.OpeningMessage=input.OpeningMessage.Trim();
        if(id is null) db.Scenarios.Add(scenario); else scenario.Version++;
        await Save(token);return ScenarioDto(scenario);
    }
    internal async Task<ScenarioView> ChangeScenario(Profile actor,Guid id,string target,int version,CancellationToken token)
    {
        var s=await Scenario(actor,id,token);
        if(s.Version!=version || (target=="active" && s.Status!="draft") || (target=="archived" && s.Status=="archived")) throw Conflict("scenario_state");
        if(target=="active") _=await DocumentContext(actor.OrganizationId,s.Documents.OrderBy(d=>d.SortOrder).Select(d=>d.DocumentId).ToArray(),token);
        s.Status=target;s.Version++;s.UpdatedAtUtc=time.GetUtcNow();await Save(token);return ScenarioDto(s);
    }
    internal async Task<ScenarioView> GetScenario(Profile actor,Guid id,CancellationToken token)=>ScenarioDto(await Scenario(actor,id,token));
    internal async Task<SimulationPage<ScenarioView>> ListScenarios(Profile actor,int offset,int limit,CancellationToken token)
    {
        Paging(offset,limit); var query=db.Scenarios.Include(s=>s.Documents).AsNoTracking().Where(s=>s.OrganizationId==actor.OrganizationId);
        var rows=await query.OrderByDescending(s=>s.CreatedAtUtc).ThenBy(s=>s.Id).Skip(offset).Take(limit+1).ToArrayAsync(token);
        return new(rows.Take(limit).Select(ScenarioDto).ToArray(),rows.Length>limit?offset+limit:null);
    }
    internal async Task<AvailableScenario[]> Available(Profile actor,CancellationToken token)
    {
        var scenarios=await db.Scenarios.AsNoTracking().Where(s=>s.OrganizationId==actor.OrganizationId && s.Status=="active").OrderBy(s=>s.CreatedAtUtc).ToArrayAsync(token);
        var history=await Accessible(actor).AsNoTracking().Select(s=>new{s.Id,s.ScenarioId,s.Status}).ToArrayAsync(token);
        return scenarios.Select(s=>new AvailableScenario(s.Id,s.Title,s.Description,s.EmployeeGoal,Math.Max(0,Rules.MaxSessionsPerScenario-history.Count(h=>h.ScenarioId==s.Id)),history.FirstOrDefault(h=>h.ScenarioId==s.Id && h.Status=="active")?.Id)).ToArray();
    }
    internal async Task<SessionView> Start(Profile actor,StartSimulation input,CancellationToken token)
    {
        if(input.RequestId==Guid.Empty) throw Invalid();
        if(input.ScenarioId==Guid.Empty)throw Invalid();
        llm.Authorize(actor.OrganizationId);
        await using var tx=await db.Database.BeginTransactionAsync(token);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({actor.Id.GetHashCode()},{input.ScenarioId.GetHashCode()})",token);
        var existing=await Accessible(actor).Include(s=>s.Messages).Include(s=>s.Evaluation).SingleOrDefaultAsync(s=>s.StartRequestId==input.RequestId,token);
        if(existing is not null)
        {
            if(existing.ScenarioId!=input.ScenarioId)throw Conflict("idempotency_mismatch");
            await tx.CommitAsync(token); return await View(existing,token);
        }
        var scenario=await db.Scenarios.Include(s=>s.Documents).SingleOrDefaultAsync(s=>s.OrganizationId==actor.OrganizationId && s.Id==input.ScenarioId && s.Status=="active",token) ?? throw Missing();
        if(await Accessible(actor).AnyAsync(s=>s.ScenarioId==scenario.Id && s.Status=="active",token))throw Conflict("simulation_active");
        if(await Accessible(actor).CountAsync(s=>s.ScenarioId==scenario.Id,token)>=Rules.MaxSessionsPerScenario)throw Conflict("simulation_limit");
        var context=await DocumentContext(actor.OrganizationId,scenario.Documents.OrderBy(d=>d.SortOrder).Select(d=>d.DocumentId).ToArray(),token);
        var session=new SimulationSession {Id=Guid.NewGuid(),OrganizationId=actor.OrganizationId,ScenarioId=scenario.Id,
            EmployeeId=actor.Id,StartRequestId=input.RequestId,StartedAtUtc=time.GetUtcNow(),
            ScenarioSnapshot=JsonSerializer.Serialize(ScenarioDto(scenario),SimulationRules.Json),CourseContext=context};
        session.Messages.Add(Message(session,"customer",scenario.OpeningMessage,1));
        llm.Context(session,false);llm.Context(session,true);db.Sessions.Add(session);await Save(token);await tx.CommitAsync(token);return await View(session,token);
    }
    internal async Task EnsureCanTranscribe(Profile actor,Guid id,CancellationToken token)
    {
        if(actor.Role!=UserRole.Employee)throw new SimulationError(403,"forbidden","Employee access required.");
        var state=await db.Sessions.AsNoTracking().Where(s=>s.OrganizationId==actor.OrganizationId && s.EmployeeId==actor.Id && s.Id==id)
            .Select(s=>new {s.Status,Count=s.Messages.Count(m=>m.Role=="employee")}).SingleOrDefaultAsync(token)??throw Missing();
        if(state.Status!="active")throw Conflict("simulation_closed");
        if(state.Count>=Rules.MaxEmployeeMessages)throw Conflict("simulation_message_limit");
        llm.Authorize(actor.OrganizationId);
    }
    internal async Task<SessionView> Get(Profile actor,Guid id,CancellationToken token)=>await View(await Session(actor,id,false,token),token);
    internal async Task<SessionView> Send(Profile actor,Guid id,SendSimulationMessage input,CancellationToken token)
    {
        if(input.ClientMessageId==Guid.Empty || string.IsNullOrWhiteSpace(input.Text) || input.Text.Length>Rules.MaxMessageCharacters)throw new SimulationError(400,"invalid_message","Message is empty or too long.");
        await using var tx=await db.Database.BeginTransactionAsync(token);
        var session=await Session(actor,id,true,token);
        var previous=session.Messages.SingleOrDefault(m=>m.ClientMessageId==input.ClientMessageId);
        if(previous is not null)
        {
            if(previous.Content!=input.Text.Trim())throw Conflict("idempotency_mismatch");
            await tx.CommitAsync(token);return await View(session,token);
        }
        if(session.Status!="active")throw Conflict("simulation_closed");
        if(session.Messages.Count(m=>m.Role=="employee")>=Rules.MaxEmployeeMessages)throw Conflict("simulation_message_limit");
        await ModelSlot(token);
        var reply=await llm.ReplyAsync(session,input.Text.Trim(),token);
        var employee=Message(session,"employee",input.Text.Trim(),session.Messages.Count+1,input.ClientMessageId);
        var customer=Message(session,"customer",reply,session.Messages.Count+2);
        session.Messages.Add(employee);session.Messages.Add(customer);db.Messages.AddRange(employee,customer);
        await Save(token);await tx.CommitAsync(token);return await View(session,token);
    }
    internal async Task<SessionView> Complete(Profile actor,Guid id,bool retry,CancellationToken token)
    {
        // Persist closure independently: failure or cancellation of evaluation never loses the transcript.
        await using(var tx=await db.Database.BeginTransactionAsync(token))
        {
            var session=await Session(actor,id,true,token);
            if(session.Status=="active")
            {
                if(retry || !session.Messages.Any(m=>m.Role=="employee"))throw Conflict("insufficient_dialogue");
                session.Status="completed";session.CompletedAtUtc=time.GetUtcNow();await Save(token);
            }
            if(session.Status!="completed")throw Conflict("simulation_closed");
            await tx.CommitAsync(token);
        }
        db.ChangeTracker.Clear();
        await using var evaluationTx=await db.Database.BeginTransactionAsync(token);
        var s=await Session(actor,id,true,token);
        if(s.EvaluationStatus=="completed")
        {
            if(retry)throw Conflict("evaluation_not_retryable");
            await evaluationTx.CommitAsync(token);return await View(s,token);
        }
        if((retry && s.EvaluationStatus!="failed") || (!retry && s.EvaluationStatus=="failed"))throw Conflict("evaluation_not_retryable");
        if(s.EvaluationAttempts>=Rules.MaxEvaluationAttempts)throw Conflict("evaluation_limit");
        if(s.RetryAfterUtc>time.GetUtcNow())throw Conflict("evaluation_retry_later");
        await ModelSlot(token);
        s.EvaluationAttempts++;
        EvaluationResult result;
        try
        {
            result=await llm.EvaluateAsync(s,token);
        }
        catch(OperationCanceledException)
        {
            // Client disconnects during the model call still consume a persisted attempt.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            s.EvaluationStatus="failed";s.EvaluationError="ai_cancelled";s.RetryAfterUtc=time.GetUtcNow().AddSeconds(Rules.EvaluationRetrySeconds);
            await Save(cleanup.Token);await evaluationTx.CommitAsync(cleanup.Token);throw;
        }
        catch(Exception e) when(e is LlmFailure or SimulationError)
        {
            s.EvaluationStatus="failed";s.EvaluationError=e is LlmFailure l ? l.Code : ((SimulationError)e).Code;
            var delay=e is LlmFailure {RetryAfter: {} seconds}?Math.Max(seconds,Rules.EvaluationRetrySeconds):Rules.EvaluationRetrySeconds;
            s.RetryAfterUtc=time.GetUtcNow().AddSeconds(delay);await Save(token);await evaluationTx.CommitAsync(token);throw;
        }
        // Storage failures roll back the whole evaluation; they are never recorded as provider errors.
        var evaluation=new SimulationEvaluation {Id=Guid.NewGuid(),SessionId=s.Id,ModelName=ai.Value.Models.Primary,Provider=ai.Value.Provider,
            TotalScore=SimulationRules.Total(result),ScorePercent=SimulationRules.Percent(result),ResultJson=JsonSerializer.Serialize(result,SimulationRules.Json),CreatedAtUtc=time.GetUtcNow()};
        db.Evaluations.Add(evaluation);s.Evaluation=evaluation;s.EvaluationStatus="completed";s.EvaluationError=null;s.RetryAfterUtc=null;
        await Save(token);await evaluationTx.CommitAsync(token);return await View(s,token);
    }
    internal async Task<SimulationPage<SessionView>> History(Profile actor,Guid? employeeId,Guid? scenarioId,int offset,int limit,CancellationToken token)
    {
        Paging(offset,limit);
        var query=Accessible(actor).AsNoTracking();
        if(employeeId is {} eid)query=query.Where(s=>s.EmployeeId==eid);
        if(scenarioId is {} sid)query=query.Where(s=>s.ScenarioId==sid);
        var rows=await query.Include(s=>s.Messages).Include(s=>s.Evaluation).AsSingleQuery().OrderByDescending(s=>s.StartedAtUtc).ThenBy(s=>s.Id).Skip(offset).Take(limit+1).ToArrayAsync(token);
        var result=new List<SessionView>();foreach(var s in rows.Take(limit))result.Add(await View(s,token));
        return new(result.ToArray(),rows.Length>limit?offset+limit:null);
    }
    private IQueryable<SimulationSession> Accessible(Profile actor)=>db.Sessions.Where(s=>s.OrganizationId==actor.OrganizationId && (actor.Role==UserRole.Manager || s.EmployeeId==actor.Id));
    private async Task<SimulationSession> Session(Profile actor,Guid id,bool locked,CancellationToken token)
    {
        if(!locked)return await Accessible(actor).AsNoTracking().Include(s=>s.Messages).Include(s=>s.Evaluation).AsSingleQuery().SingleOrDefaultAsync(s=>s.Id==id,token) ?? throw Missing();
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '2s'",token);
        SimulationSession[] rows;
        try { rows=await db.Sessions.FromSql($"SELECT * FROM simulator.sessions WHERE \"OrganizationId\"={actor.OrganizationId} AND \"Id\"={id} AND \"EmployeeId\"={actor.Id} FOR UPDATE").ToArrayAsync(token); }
        catch(Npgsql.PostgresException e) when(e.SqlState==Npgsql.PostgresErrorCodes.LockNotAvailable) { throw Conflict("simulation_conflict"); }
        var session=rows.SingleOrDefault()??throw Missing();
        await db.Entry(session).Collection(s=>s.Messages).LoadAsync(token);await db.Entry(session).Reference(s=>s.Evaluation).LoadAsync(token);return session;
    }
    private async Task<string> DocumentContext(Guid organizationId,Guid[] ids,CancellationToken token)
    {
        if(ids.Length==0)return "";
        IReadOnlyList<ReadySource> sources;
        try { sources=await documents.ReadReadySourcesAsync(organizationId,ids,token); }
        catch(DocumentError e) { throw new SimulationError(e.Status,e.Code,e.Message); }
        var context=JsonSerializer.Serialize(sources.Select((s,i)=>new {number=i+1,text=s.ExtractedText}),SimulationRules.Json);
        if(Encoding.UTF8.GetByteCount(context)>Rules.MaxDocumentBytes)
            throw new SimulationError(422,"simulation_context_limit","Selected documents exceed the context budget. Choose fewer or shorter documents.");
        return context;
    }
    private async Task ModelSlot(CancellationToken token)
    {
        for(var i=0;i<Rules.MaxConcurrentRequests;i++)
            if(await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(547801,{i}) AS \"Value\"").SingleAsync(token))return;
        throw new SimulationError(429,"simulation_busy","All simulation model slots are busy.");
    }
    private async Task<SimulationScenario> Scenario(Profile actor,Guid id,CancellationToken token)=>
        await db.Scenarios.Include(s=>s.Documents).SingleOrDefaultAsync(s=>s.OrganizationId==actor.OrganizationId && s.Id==id,token) ?? throw Missing();
    private async Task<SessionView> View(SimulationSession s,CancellationToken token)
    {
        var snapshot=JsonSerializer.Deserialize<ScenarioView>(s.ScenarioSnapshot,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var employee=(await users.GetUsersAsync(s.OrganizationId,[s.EmployeeId],token)).SingleOrDefault();
        var remainingSessions=await db.Scenarios.AnyAsync(x=>x.OrganizationId==s.OrganizationId && x.Id==s.ScenarioId && x.Status=="active",token)
            ?Math.Max(0,Rules.MaxSessionsPerScenario-await db.Sessions.CountAsync(x=>x.OrganizationId==s.OrganizationId && x.ScenarioId==s.ScenarioId && x.EmployeeId==s.EmployeeId,token)):0;
        return new(s.Id,s.ScenarioId,s.EmployeeId,employee?.DisplayName??"Сотрудник",snapshot.Title,snapshot.EmployeeGoal,snapshot.CustomerRole,s.Status,s.StartedAtUtc,s.CompletedAtUtc,
            s.EvaluationStatus,s.EvaluationError,s.EvaluationAttempts,s.RetryAfterUtc,Math.Max(0,Rules.MaxEmployeeMessages-s.Messages.Count(m=>m.Role=="employee")),remainingSessions,Rules.MaxMessageCharacters,Math.Max(0,Rules.MaxEvaluationAttempts-s.EvaluationAttempts),ai.Value.Provider,
            s.Messages.OrderBy(m=>m.SequenceNumber).Select(m=>new MessageView(m.Id,m.SequenceNumber,m.Role,m.Content,m.CreatedAtUtc)).ToArray(),
            s.Evaluation is {} e?new(e.ModelName,e.Provider,e.TotalScore,e.ScorePercent,e.CreatedAtUtc,JsonSerializer.Deserialize<EvaluationResult>(e.ResultJson,SimulationRules.Json)!):null);
    }
    private SimulationMessage Message(SimulationSession s,string role,string content,int number,Guid? clientId=null)=>new(){Id=Guid.NewGuid(),SessionId=s.Id,Role=role,Content=content,SequenceNumber=number,ClientMessageId=clientId,CreatedAtUtc=time.GetUtcNow()};
    private static ScenarioView ScenarioDto(SimulationScenario s)=>new(s.Id,s.Documents.OrderBy(d=>d.SortOrder).Select(d=>d.DocumentId).ToArray(),s.Status,s.Version,s.Title,s.Description,s.EmployeeGoal,s.CustomerRole,s.Situation,s.CustomerBehavior,s.CustomerNeeds,s.Objections,s.OpeningMessage);
    private static void Paging(int offset,int limit){if(offset<0 || limit is <1 or >100)throw Invalid();}
    private async Task Save(CancellationToken token)
    {
        try{await db.SaveChangesAsync(token);}catch(DbUpdateConcurrencyException){throw Conflict("concurrent_change");}
        catch(DbUpdateException e) when(e.InnerException is Npgsql.PostgresException{SqlState:Npgsql.PostgresErrorCodes.UniqueViolation}){throw Conflict("simulation_conflict");}
    }
    private static SimulationError Missing()=>new(404,"not_found","Resource not found.");
    private static SimulationError Invalid()=>new(400,"invalid_request","Invalid request.");
    private static SimulationError Conflict(string code)=>new(409,code,"Simulation state conflicts with the request.");
}

// Reporting receives safe read-only DTOs; every call still checks role, organization and owner.
internal sealed class SimulationResultsReader(SalesSimulations service)
{
    internal Task<SimulationPage<SessionView>> ReadAsync(Profile actor,Guid? employeeId,Guid? scenarioId,int offset,int limit,CancellationToken token)=>
        service.History(actor,employeeId,scenarioId,offset,limit,token);
}
