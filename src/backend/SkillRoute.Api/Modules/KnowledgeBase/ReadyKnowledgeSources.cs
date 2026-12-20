using Microsoft.EntityFrameworkCore;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal sealed record ReadySource(Guid DocumentId, string FileName, string ExtractedText);

internal sealed class ReadyKnowledgeSources(KnowledgeDbContext db)
{
    internal async Task<IReadOnlyList<ReadySource>> ReadReadySourcesAsync(Guid organizationId,
        IReadOnlyList<Guid> documentIds, CancellationToken token)
    {
        if (documentIds.Count is < 1 or > 5 || documentIds.Distinct().Count() != documentIds.Count)
        {
            throw new ArgumentException("Supply one to five distinct document IDs.", nameof(documentIds));
        }

        var rows = await db.Documents.AsNoTracking()
            .Where(document => document.OrganizationId == organizationId && documentIds.Contains(document.Id))
            .Select(document => new
            {
                document.Id, document.FileName, document.Status, Text = document.Text!.ExtractedText
            }).ToDictionaryAsync(document => document.Id, token);
        if (rows.Count != documentIds.Count) throw DocumentError.Missing();
        if (rows.Values.Any(row => row.Status != DocumentStatus.Ready || row.Text is null))
        {
            throw new DocumentError(409, "documents_not_ready", "One or more sources are unavailable for use.");
        }

        return documentIds.Select(id => new ReadySource(id, rows[id].FileName, rows[id].Text)).ToArray();
    }
}
