using SkillRoute.Api.Modules.KnowledgeBase;

namespace SkillRoute.UnitTests;

public sealed class DocumentTextBufferTests
{
    [Fact]
    public void NormalizesLineBreaksAndKeepsParagraphsAndColumns()
    {
        var buffer = new DocumentTextBuffer(100);
        buffer.Append("  Первая    строка\r", default);
        buffer.Append("\n\r\nВторая\0\tколонка \n\n", default);
        Assert.Equal("Первая строка\n\nВторая\tколонка", buffer.ToString());
    }

    [Fact]
    public void RejectsTextOverLimitInsteadOfTruncating()
    {
        var buffer = new DocumentTextBuffer(5);
        buffer.Append("Текст\n", default);
        Assert.Equal("Текст", buffer.ToString());
        var error = Assert.Throws<DocumentError>(() => buffer.Append("дальше", default));
        Assert.Equal("document_limits_exceeded", error.Code);
    }
}
