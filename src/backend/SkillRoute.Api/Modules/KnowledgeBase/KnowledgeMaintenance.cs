using Microsoft.EntityFrameworkCore;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal sealed class KnowledgeMaintenance(IServiceScopeFactory scopeFactory, DocumentStorage storage,
    TimeProvider time, ILogger<KnowledgeMaintenance> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var ticker = new PeriodicTimer(TimeSpan.FromMinutes(2), time);
        while (await ticker.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<KnowledgeDbContext>();
                var documents = scope.ServiceProvider.GetRequiredService<KnowledgeDocuments>();
                var deleting = await db.Documents.AsNoTracking().Where(document => document.Status == DocumentStatus.Deleting)
                    .OrderBy(document => document.CreatedAt).Take(100)
                    .Select(document => new { document.OrganizationId, document.Id }).ToListAsync(stoppingToken);
                foreach (var row in deleting)
                {
                    await RecoverAsync(row.Id, () => documents.FinishDeleteAsync(row.OrganizationId, row.Id, stoppingToken));
                }

                foreach (var file in storage.FindOldFiles(time.GetUtcNow().AddHours(-2)))
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    if (file.Staged)
                    {
                        await RecoverAsync(file.Id, () =>
                        {
                            storage.DeleteStaged(file.OrganizationId, file.Id);
                            return Task.CompletedTask;
                        });
                    }
                    else
                    {
                        await RecoverAsync(file.Id, () => documents.RemoveOrphanAsync(file.OrganizationId, file.Id, stoppingToken));
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning("Knowledge Base cleanup could not run ({ErrorType}); the next run will retry.",
                    exception.GetType().Name);
            }
        }
    }

    private async Task RecoverAsync(Guid id, Func<Task> recover)
    {
        try { await recover(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("File cleanup will be retried for document {DocumentId}", id);
        }
    }
}
