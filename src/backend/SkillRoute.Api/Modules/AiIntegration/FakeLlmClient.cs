using System.Text.Json;

namespace SkillRoute.Api.Modules.AiIntegration;

internal sealed class FakeLlmClient : ILlmClient
{
    public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.SchemaName == "sales_dialogue")
        {
            using var data = JsonDocument.Parse(request.Messages[1].Content);
            var number = data.RootElement.GetProperty("transcript").GetArrayLength();
            return Task.FromResult(new LlmCompletion($"Спасибо за уточнение. Как ваше предложение поможет нам решить задачу? Меня также беспокоят затраты на внедрение. Ход {number}.", "stop", null, null));
        }
        if (request.SchemaName == "sales_evaluation")
        {
            using var data = JsonDocument.Parse(request.Messages[1].Content);
            var evidence = data.RootElement.GetProperty("transcript").EnumerateArray().Where(m => m.GetProperty("role").GetString() == "employee").Select(m => m.GetProperty("number").GetInt32()).ToArray();
            var evaluation = JsonSerializer.Serialize(new {
                criteria = new[] { "NeedsDiscovery", "ProductPresentation", "ObjectionHandling", "ArgumentAccuracy", "Closing" }.Select(code => new { code, score = 3, explanation = "Демонстрационная учебная оценка. Проверьте аргументы и следующий шаг.", evidenceMessageNumbers = evidence }),
                strengths = new[] { "Поддержал деловой диалог." }, weaknesses = new[] { "Следует подробнее уточнить потребности." }, recommendations = new[] { "Уточните бюджет, сроки и договоритесь о следующем шаге." }, summary = "Учебная демонстрация FakeLlmClient: оценка фиксирована и не измеряет реальные навыки."
            });
            return Task.FromResult(new LlmCompletion(evaluation, "stop", null, null));
        }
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
