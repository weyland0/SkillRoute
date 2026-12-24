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
        throw new InvalidOperationException("Unsupported fake operation.");
    }
}
