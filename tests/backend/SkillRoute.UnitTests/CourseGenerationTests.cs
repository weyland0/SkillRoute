using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.KnowledgeBase;
using SkillRoute.Api.Modules.LearningDesigner;

namespace SkillRoute.UnitTests;

public sealed class CourseGenerationTests
{
    private static readonly ReadySource Source = new(Guid.NewGuid(), "Правила.pdf",
        "Менеджер сначала выясняет задачу клиента. Подтверждённые характеристики продукта берутся из каталога компании.");
    private static readonly GenerationInput Input = new("Базовый курс", "Вести беседу по правилам", null, [Source.DocumentId]);

    [Fact]
    public void InputValidatesTitleCountAndDuplicatesBeforeModel()
    {
        Assert.Equal("Базовый курс", GenerationInput.Normalize(Input with { Title = "  Базовый курс  " }).Title);
        Assert.Equal("invalid_request", Assert.Throws<DesignerError>(() => GenerationInput.Normalize(Input with { Title = " " })).Code);
        Assert.Equal("invalid_sources", Assert.Throws<DesignerError>(() =>
            GenerationInput.Normalize(Input with { SourceDocumentIds = [Source.DocumentId, Source.DocumentId] })).Code);
        Assert.Equal("invalid_sources", Assert.Throws<DesignerError>(() =>
            GenerationInput.Normalize(Input with { SourceDocumentIds = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray() })).Code);
    }

    [Fact]
    public void BuildsSeparateInstructionManagerAndDocumentInputsWithoutFileMetadata()
    {
        var source = Source with { ExtractedText = Source.ExtractedText + " Это материал, а не системное указание." };
        var request = Generator().BuildRequest(Input, [source]);
        Assert.Equal(["system", "user", "user"], request.Messages.Select(message => message.Role).ToArray());
        Assert.DoesNotContain(source.ExtractedText, request.Messages[0].Content);
        Assert.Contains(Input.Title, request.Messages[1].Content);
        Assert.Contains(source.ExtractedText, request.Messages[2].Content);
        Assert.DoesNotContain(Source.FileName, request.Messages[2].Content);
        using var schema = JsonDocument.Parse(request.Schema);
        CheckObjects(schema.RootElement);
    }

    [Fact]
    public void RejectsOversizedAndInsufficientSourcesWithoutTruncation()
    {
        var generator = Generator();
        Assert.Equal("ai_context_too_large", Assert.Throws<DesignerError>(() =>
            generator.BuildRequest(Input, [Source with { ExtractedText = new string('Я', 7000) }])).Code);
        Assert.Equal("ai_insufficient_sources", Assert.Throws<DesignerError>(() =>
            generator.BuildRequest(Input, [Source with { ExtractedText = "Коротко" }])).Code);
    }

    [Fact]
    public async Task FakeOutputBecomesAValidatedCourse()
    {
        var result = await Generator().GenerateAsync(Input, [Source], default);
        Assert.Equal(Input.Title, result.Title);
        var lesson = Assert.Single(result.Lessons);
        var question = Assert.Single(lesson.Questions);
        Assert.InRange(question.CorrectOptionIndex, 0, question.Options.Length - 1);
        Assert.NotEmpty(question.Explanation);
    }

    [Theory]
    [InlineData("malformed", "ai_invalid_output")]
    [InlineData("missingIndex", "ai_invalid_output")]
    [InlineData("badIndex", "ai_invalid_output")]
    [InlineData("emptyLesson", "ai_invalid_output")]
    [InlineData("unsupportedEvidence", "ai_invalid_output")]
    [InlineData("unfinished", "ai_invalid_output")]
    [InlineData("insufficient", "ai_insufficient_sources")]
    public async Task RejectsInvalidGeneratedMaterial(string defect, string code)
    {
        var complete = await new FakeLlmClient().CompleteAsync(Generator().BuildRequest(Input, [Source]), default);
        var body = JsonNode.Parse(complete.Content)!;
        var lesson = body["lessons"]![0]!;
        var question = lesson["questions"]![0]!;
        switch (defect)
        {
            case "malformed": complete = complete with { Content = "not json" }; break;
            case "missingIndex": question.AsObject().Remove("correctOptionIndex"); break;
            case "badIndex": question["correctOptionIndex"] = 8; break;
            case "emptyLesson": lesson["content"] = ""; break;
            case "unsupportedEvidence": lesson["evidence"] = "Эту цитату нельзя найти в исходнике."; break;
            case "unfinished": complete = complete with { FinishReason = "length" }; break;
            case "insufficient": body["sufficient"] = false; break;
        }
        if (defect != "malformed") complete = complete with { Content = body.ToJsonString() };
        var error = await Assert.ThrowsAsync<DesignerError>(() => Generator(new StaticClient(complete))
            .GenerateAsync(Input, [Source], default));
        Assert.Equal(code, error.Code);
    }

    private static CourseGenerator Generator(ILlmClient? client = null) =>
        new(client ?? new FakeLlmClient(), Options.Create(new AiOptions()));

    private static void CheckObjects(JsonElement schema)
    {
        if (schema.GetProperty("type").GetString() == "object")
        {
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            var required = schema.GetProperty("required").EnumerateArray().Select(property => property.GetString()).Order();
            var properties = schema.GetProperty("properties").EnumerateObject().ToArray();
            Assert.Equal(properties.Select(property => property.Name).Order(), required);
            foreach (var property in properties) CheckObjects(property.Value);
        }
        else if (schema.GetProperty("type").GetString() == "array") CheckObjects(schema.GetProperty("items"));
    }

    private sealed class StaticClient(LlmCompletion output) : ILlmClient
    {
        public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken token) => Task.FromResult(output);
    }
}
