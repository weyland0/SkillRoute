using System.Text.Json;

namespace SkillRoute.Api.Modules.AiIntegration;

internal sealed class FakeLlmClient : ILlmClient
{
    public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var input = JsonDocument.Parse(request.Messages[1].Content);
        using var documents = JsonDocument.Parse(request.Messages[2].Content);
        var title = input.RootElement.GetProperty("title").GetString()!;
        var lessons = documents.RootElement.GetProperty("sources").EnumerateArray().Select((source, index) =>
        {
            var text = source.GetProperty("text").GetString()!;
            var end = Math.Min(text.Length, 200);
            if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end--;
            var excerpt = text[..end].Trim();
            return new
            {
                sortOrder = index + 1,
                title = $"Корпоративный материал {index + 1}",
                content = $"Прочитайте отрывок и определите, какие сведения менеджер может подтвердить покупателю.\n\n{excerpt}",
                sourceNumber = index + 1,
                evidence = excerpt,
                questions = new[]
                {
                    new
                    {
                        sortOrder = 1,
                        text = "На что следует опираться, когда вы представляете предложение компании?",
                        options = new[] { "На сведения из утверждённого корпоративного материала.", "На предположения о продукте.", "На обещания, которых нет в документах." },
                        correctOptionIndex = 0,
                        explanation = "Используйте факты из корпоративного источника и уточняйте всё, что в нём не описано."
                    }
                }
            };
        }).ToArray();

        var content = JsonSerializer.Serialize(new
        {
            sufficient = lessons.Length != 0,
            title,
            description = "Практическое знакомство менеджера по продажам с выбранными корпоративными материалами.",
            learningObjectives = new[] { "Находить подтверждённые сведения и применять их в разговоре с покупателем." },
            lessons
        });
        return Task.FromResult(new LlmCompletion(content, "stop", null, null));
    }
}
