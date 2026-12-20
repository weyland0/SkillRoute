using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.KnowledgeBase;

namespace SkillRoute.Api.Modules.LearningDesigner;

internal sealed class LearningPrograms(LearningDesignerDbContext db, ReadyKnowledgeSources knowledge,
    CourseGenerator generator, GenerationGate gate, IOptions<AiOptions> options, TimeProvider time)
{
    internal async Task<ProgramView> GenerateAsync(Guid organization, Guid creator, GenerationInput input, Guid? generationKey,
        CancellationToken token)
    {
        input = GenerationInput.Normalize(input);
        var fingerprint = generationKey.HasValue ? Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input))) : null;
        var replay = await FindReplayAsync(organization, creator, generationKey, fingerprint, token);
        if (replay is not null) return ProgramView.From(replay);

        CheckProvider(organization);
        using var assignment = gate.Enter(organization);
        replay = await FindReplayAsync(organization, creator, generationKey, fingerprint, token);
        if (replay is not null) return ProgramView.From(replay);

        var sources = await knowledge.ReadReadySourcesAsync(organization, input.SourceDocumentIds, token);
        gate.CountAttempt(organization);
        var course = await generator.GenerateAsync(input, sources, token);
        var now = time.GetUtcNow();
        var program = new LearningProgram
        {
            Id = Guid.NewGuid(), OrganizationId = organization, CreatedByUserId = creator,
            CreatedAtUtc = now, UpdatedAtUtc = now, Status = ProgramStatus.Draft, GenerationKey = generationKey,
            GenerationFingerprint = fingerprint,
            GenerationModel = options.Value.Provider == "Fake" ? "fake" : options.Value.Models.Primary
        };
        program.Sources.AddRange(sources.Select((source, position) => new LearningSource
        {
            ProgramId = program.Id, DocumentId = source.DocumentId, FileName = source.FileName, SortOrder = position + 1
        }));
        Apply(program, course, isNew: true);
        db.Programs.Add(program);
        // EF Core commits the program, its source snapshots, lessons and questions in one transaction.
        await db.SaveChangesAsync(token);
        return ProgramView.From(program);
    }

    internal async Task<ProgramPage> ListAsync(Guid organization, int limit, string? cursor,
        string? status, CancellationToken token)
    {
        if (limit is < 1 or > 100)
        {
            throw new DesignerError(400, "invalid_request", "Limit must be between 1 and 100.");
        }

        var state = status switch
        {
            null => (ProgramStatus?)null,
            "draft" => ProgramStatus.Draft,
            "published" => ProgramStatus.Published,
            _ => throw new DesignerError(400, "invalid_request", "Unsupported program status.")
        };
        var query = db.Programs.AsNoTracking().Where(program => program.OrganizationId == organization);
        if (state.HasValue) query = query.Where(program => program.Status == state.Value);
        if (cursor is not null)
        {
            var position = DecodeCursor(cursor, organization, status);
            query = query.Where(program => program.CreatedAtUtc < position.CreatedAt ||
                program.CreatedAtUtc == position.CreatedAt && program.Id.CompareTo(position.Id) < 0);
        }

        var rows = await query.OrderByDescending(program => program.CreatedAtUtc).ThenByDescending(program => program.Id)
            .Select(program => new ProgramSummary(program.Id, program.Title, program.Description, program.Lessons.Count,
                program.Status, program.CreatedAtUtc)).Take(limit + 1).ToListAsync(token);
        var next = rows.Count > limit ? WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(
            new Cursor(organization, status, rows[limit - 1].CreatedAtUtc, rows[limit - 1].Id))) : null;
        return new ProgramPage(rows.Take(limit).ToArray(), next);
    }

    internal async Task<ProgramView> GetAsync(Guid organization, Guid id, CancellationToken token) =>
        ProgramView.From(await LoadAsync(organization, id, tracking: false, token));

    internal async Task<ProgramView> UpdateAsync(Guid organization, Guid id, int revision, DraftContent input,
        CancellationToken token)
    {
        var program = await LoadAsync(organization, id, tracking: true, token);
        EnsureEditable(program, revision);
        var course = CourseValidation.Validate(input);
        ValidateOwnership(program, course);
        Apply(program, course, isNew: false);
        await SaveRevisionAsync(program, token);
        return ProgramView.From(program);
    }

    internal async Task<ProgramView> PublishAsync(Guid organization, Guid user, Guid id, int revision,
        bool confirmed, CancellationToken token)
    {
        var program = await LoadAsync(organization, id, tracking: true, token);
        EnsureEditable(program, revision);
        if (!confirmed) throw new DesignerError(422, "review_required", "Confirm that you reviewed the program.");

        if (!program.Lessons.OrderBy(lesson => lesson.SortOrder).Select(lesson => lesson.SortOrder)
                .SequenceEqual(Enumerable.Range(1, program.Lessons.Count)) ||
            program.Lessons.Any(lesson => !lesson.Questions.OrderBy(question => question.SortOrder)
                .Select(question => question.SortOrder).SequenceEqual(Enumerable.Range(1, lesson.Questions.Count))))
        {
            throw new DesignerError(422, "invalid_program", "Lesson or question order is invalid.");
        }

        CourseValidation.Validate(new DraftContent(program.Title, program.Description, program.LearningObjectives,
            program.Lessons.Select(lesson => new DraftLesson(lesson.Id, lesson.Title, lesson.Content,
                lesson.Questions.Select(question => new DraftQuestion(question.Id, question.Text, question.Options,
                    question.CorrectOptionIndex, question.Explanation)).ToArray())).ToArray()));
        program.Status = ProgramStatus.Published;
        program.PublishedAtUtc = time.GetUtcNow();
        program.ReviewedByUserId = user;
        await SaveRevisionAsync(program, token);
        return ProgramView.From(program);
    }

    internal async Task DeleteAsync(Guid organization, Guid id, int revision, CancellationToken token)
    {
        var program = await LoadAsync(organization, id, tracking: false, token);
        EnsureEditable(program, revision);
        var deleted = await db.Programs.Where(row => row.OrganizationId == organization && row.Id == id &&
            row.Revision == revision && row.Status == ProgramStatus.Draft).ExecuteDeleteAsync(token);
        if (deleted == 0) throw Stale();
    }

    internal bool IsConfigured(Guid organization) => options.Value.Provider != "Groq" ||
        (!string.IsNullOrWhiteSpace(options.Value.Groq.ApiKey) && options.Value.AllowedOrganizations.Contains(organization));

    private void CheckProvider(Guid organization)
    {
        if (options.Value.Provider != "Groq") return;
        if (string.IsNullOrWhiteSpace(options.Value.Groq.ApiKey))
        {
            throw new LlmFailure(503, "ai_not_configured", "GroqCloud is not configured.");
        }
        if (!options.Value.AllowedOrganizations.Contains(organization))
        {
            throw new DesignerError(403, "ai_disabled", "External AI has not been enabled for this organization.");
        }
    }

    private IQueryable<LearningProgram> Graph(bool tracking) =>
        (tracking ? db.Programs : db.Programs.AsNoTracking()).Include(program => program.Sources)
            .Include(program => program.Lessons).ThenInclude(lesson => lesson.Questions).AsSingleQuery();

    private async Task<LearningProgram> LoadAsync(Guid organization, Guid id, bool tracking, CancellationToken token) =>
        await Graph(tracking).SingleOrDefaultAsync(program => program.OrganizationId == organization && program.Id == id, token)
        ?? throw new DesignerError(404, "not_found", "Program not found.");

    private async Task<LearningProgram?> FindReplayAsync(Guid organization, Guid creator, Guid? generationKey,
        string? fingerprint, CancellationToken token)
    {
        if (!generationKey.HasValue) return null;
        var existing = await Graph(tracking: false).SingleOrDefaultAsync(program => program.OrganizationId == organization &&
            program.CreatedByUserId == creator && program.GenerationKey == generationKey, token);
        if (existing is not null && existing.GenerationFingerprint != fingerprint)
        {
            throw new DesignerError(409, "idempotency_mismatch", "The generation key was already used for a different request.");
        }
        return existing;
    }

    private static void EnsureEditable(LearningProgram program, int revision)
    {
        if (program.Status != ProgramStatus.Draft)
        {
            throw new DesignerError(409, "invalid_state", "Published programs cannot be changed.");
        }
        if (program.Revision != revision) throw Stale();
    }

    private async Task SaveRevisionAsync(LearningProgram program, CancellationToken token)
    {
        program.Revision++;
        program.UpdatedAtUtc = time.GetUtcNow();
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { throw Stale(); }
    }

    private static void ValidateOwnership(LearningProgram program, ValidCourse input)
    {
        var existingLessons = program.Lessons.ToDictionary(lesson => lesson.Id);
        foreach (var lesson in input.Lessons)
        {
            if (lesson.Id is { } id && !existingLessons.ContainsKey(id))
            {
                throw ForeignChild();
            }
            var originalIds = lesson.Id is { } present
                ? existingLessons[present].Questions.Select(question => question.Id).ToHashSet()
                : [];
            if (lesson.Questions.Any(question => question.Id is { } questionId && !originalIds.Contains(questionId)))
            {
                throw ForeignChild();
            }
        }
    }

    private void Apply(LearningProgram program, ValidCourse input, bool isNew)
    {
        program.Title = input.Title;
        program.Description = input.Description;
        program.LearningObjectives = input.LearningObjectives;
        var keepLessons = input.Lessons.Select(lesson => lesson.Id).OfType<Guid>().ToHashSet();
        var removedLessons = program.Lessons.Where(lesson => !keepLessons.Contains(lesson.Id)).ToList();
        foreach (var removed in removedLessons)
        {
            program.Lessons.Remove(removed);
            db.Remove(removed);
        }

        for (var index = 0; index < input.Lessons.Length; index++)
        {
            var candidate = input.Lessons[index];
            var lesson = candidate.Id is { } id ? program.Lessons.Single(row => row.Id == id)
                : new LearningLesson { Id = Guid.NewGuid(), ProgramId = program.Id };
            if (!candidate.Id.HasValue)
            {
                program.Lessons.Add(lesson);
                if (!isNew) db.Add(lesson);
            }
            lesson.Title = candidate.Title;
            lesson.Content = candidate.Content;
            lesson.SortOrder = index + 1;
            ApplyQuestions(lesson, candidate.Questions, isNew);
        }
    }

    private void ApplyQuestions(LearningLesson lesson, ValidQuestion[] questions, bool isNew)
    {
        var keep = questions.Select(question => question.Id).OfType<Guid>().ToHashSet();
        var removedQuestions = lesson.Questions.Where(question => !keep.Contains(question.Id)).ToList();
        foreach (var removed in removedQuestions)
        {
            lesson.Questions.Remove(removed);
            db.Remove(removed);
        }

        for (var index = 0; index < questions.Length; index++)
        {
            var candidate = questions[index];
            var question = candidate.Id is { } id ? lesson.Questions.Single(row => row.Id == id)
                : new LearningQuestion { Id = Guid.NewGuid(), LessonId = lesson.Id };
            if (!candidate.Id.HasValue)
            {
                lesson.Questions.Add(question);
                if (!isNew) db.Add(question);
            }
            question.Text = candidate.Text;
            question.Options = candidate.Options;
            question.CorrectOptionIndex = candidate.CorrectOptionIndex;
            question.Explanation = candidate.Explanation;
            question.SortOrder = index + 1;
        }
    }

    private sealed record Cursor(Guid Organization, string? Status, DateTimeOffset CreatedAt, Guid Id);

    private static Cursor DecodeCursor(string encoded, Guid organization, string? status)
    {
        if (encoded.Length <= 512)
        {
            try
            {
                var cursor = JsonSerializer.Deserialize<Cursor>(WebEncoders.Base64UrlDecode(encoded));
                if (cursor is not null && cursor.Organization == organization && cursor.Status == status &&
                    cursor.CreatedAt != default && cursor.CreatedAt.Offset == TimeSpan.Zero && cursor.Id != Guid.Empty)
                {
                    return cursor;
                }
            }
            catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException) { }
        }
        throw new DesignerError(400, "invalid_cursor", "Invalid program cursor.");
    }

    private static DesignerError Stale() => new(412, "revision_mismatch", "Reload the program before editing.");
    private static DesignerError ForeignChild() =>
        new(422, "invalid_program", "An identified lesson or question does not belong to this program or lesson.");
}
