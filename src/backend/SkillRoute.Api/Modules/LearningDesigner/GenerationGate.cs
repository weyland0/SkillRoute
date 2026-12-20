using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using SkillRoute.Api.Modules.AiIntegration;

namespace SkillRoute.Api.Modules.LearningDesigner;

internal sealed class GenerationGate : IDisposable
{
    private readonly ConcurrentDictionary<Guid, byte> running = new();
    private readonly SemaphoreSlim capacity;
    private readonly PartitionedRateLimiter<Guid> limiter;

    public GenerationGate(IOptions<AiOptions> options)
    {
        var limits = options.Value;
        capacity = new SemaphoreSlim(limits.MaxConcurrentGenerations, limits.MaxConcurrentGenerations);
        limiter = PartitionedRateLimiter.Create<Guid, Guid>(organization => RateLimitPartition.GetFixedWindowLimiter(
            organization, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.MaxGenerationsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    }

    internal IDisposable Enter(Guid organization)
    {
        if (!running.TryAdd(organization, 0))
        {
            throw new DesignerError(409, "generation_in_progress", "A generation request is already in progress.");
        }

        if (!capacity.Wait(0))
        {
            running.TryRemove(organization, out _);
            throw new LlmFailure(429, "generation_busy", "The generation service is busy.", 2);
        }

        return new Assignment(this, organization);
    }

    internal void CountAttempt(Guid organization)
    {
        using var lease = limiter.AttemptAcquire(organization);
        if (lease.IsAcquired) return;
        var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)
            ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
        throw new LlmFailure(429, "generation_quota", "The organization has exceeded its generation request quota.", wait);
    }

    private void Leave(Guid organization)
    {
        running.TryRemove(organization, out _);
        capacity.Release();
    }

    public void Dispose()
    {
        capacity.Dispose();
        limiter.Dispose();
    }

    private sealed class Assignment(GenerationGate gate, Guid organization) : IDisposable
    {
        public void Dispose() => gate.Leave(organization);
    }
}
