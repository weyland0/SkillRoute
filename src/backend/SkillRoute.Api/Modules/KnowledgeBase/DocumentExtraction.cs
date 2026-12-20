using System.Buffers;
using System.IO.Compression;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;
using Word = DocumentFormat.OpenXml.Wordprocessing;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal sealed class DocumentExtraction(IOptions<KnowledgeOptions> options)
{
    internal async Task<string> ExtractAsync(Stream input, string extension, CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var signature = new byte[5];
        var length = await input.ReadAtLeastAsync(signature, signature.Length, false, cancellationToken);
        input.Position = 0;
        if (extension == ".pdf" && (length < 5 || !signature.AsSpan().SequenceEqual("%PDF-"u8)) ||
            extension == ".docx" && (length < 4 || !signature.AsSpan(0, 4).SequenceEqual("PK"u8)))
        {
            throw DocumentError.Unsupported();
        }

        var result = new DocumentTextBuffer(limits.MaxTextCharacters);
        try
        {
            if (extension == ".pdf")
            {
                ExtractPdf(input, result, limits, cancellationToken);
            }
            else
            {
                await ExtractDocxAsync(input, result, limits, cancellationToken);
            }
        }
        catch (PdfDocumentEncryptedException)
        {
            throw ProtectedPdf();
        }
        catch (Exception exception) when (exception is PdfDocumentFormatException or
            OpenXmlPackageException or FormatException or IOException or InvalidDataException or XmlException or
            InvalidOperationException or ArgumentException or NotSupportedException or OverflowException or KeyNotFoundException)
        {
            throw DocumentError.Invalid();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var normalized = result.ToString();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new DocumentError(422, "no_extractable_text",
                "No text could be extracted. The document may contain only images.");
        }

        return normalized;
    }

    private static void ExtractPdf(Stream input, DocumentTextBuffer result, KnowledgeOptions limits, CancellationToken token)
    {
        using var pdf = PdfDocument.Open(input, new ParsingOptions
        {
            UseLenientParsing = false,
            MaxStackDepth = 64,
            UseActualText = true
        });
        if (pdf.IsEncrypted) throw ProtectedPdf();
        if (pdf.NumberOfPages > limits.MaxPdfPages) throw DocumentError.Limits();

        for (var index = 1; index <= pdf.NumberOfPages; index++)
        {
            token.ThrowIfCancellationRequested();
            var page = pdf.GetPage(index);
            result.Append(ContentOrderTextExtractor.GetText(page, new ContentOrderTextExtractor.Options
            {
                SeparateParagraphsWithDoubleNewline = true
            }), token);
            result.Append("\n\n", token);
        }
    }

    private static DocumentError ProtectedPdf() =>
        new(422, "protected_pdf", "Remove the PDF password before uploading it.");

    private static async Task ExtractDocxAsync(Stream input, DocumentTextBuffer result, KnowledgeOptions limits,
        CancellationToken token)
    {
        await CheckArchiveAsync(input, limits, token);
        input.Position = 0;
        using var document = WordprocessingDocument.Open(input, false, new OpenSettings
        {
            MaxCharactersInPart = Math.Min(limits.MaxExpandedBytes, 8 * 1024 * 1024)
        });
        if (document.DocumentType != WordprocessingDocumentType.Document) throw DocumentError.Unsupported();

        var body = document.MainDocumentPart?.Document?.Body ?? throw DocumentError.Invalid();
        WriteBlocks(body, result, token, 0);
    }

    private static async Task CheckArchiveAsync(Stream input, KnowledgeOptions limits, CancellationToken token)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > limits.MaxArchiveEntries) throw DocumentError.Limits();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
        try
        {
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                var name = entry.FullName;
                if (!names.Add(name) || name.StartsWith('/') || name.Contains('\\') ||
                    name.Split('/').Any(piece => piece is "." or ".."))
                {
                    throw DocumentError.Invalid();
                }

                if (name.EndsWith("/vbaProject.bin", StringComparison.OrdinalIgnoreCase)) throw DocumentError.Unsupported();
                if (entry.Length > limits.MaxExpandedBytes - expanded) throw DocumentError.Limits();
                await using var entryBody = entry.Open();
                long actual = 0;
                while (true)
                {
                    var read = await entryBody.ReadAsync(buffer.AsMemory(0, buffer.Length), token);
                    if (read == 0) break;
                    actual += read;
                    expanded += read;
                    if (expanded > limits.MaxExpandedBytes) throw DocumentError.Limits();
                    if (actual > entry.Length) throw DocumentError.Invalid();
                }

                if (actual != entry.Length) throw DocumentError.Invalid();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }

        if (!names.Contains("[Content_Types].xml") || !names.Contains("_rels/.rels")) throw DocumentError.Unsupported();
    }

    private static void WriteBlocks(OpenXmlElement parent, DocumentTextBuffer result, CancellationToken token, int depth,
        bool inCell = false)
    {
        if (depth > 48) throw DocumentError.Limits();
        foreach (var child in parent.ChildElements)
        {
            token.ThrowIfCancellationRequested();
            switch (child)
            {
                case Word.Paragraph paragraph:
                    WriteParagraph(paragraph, result, token);
                    result.Append(inCell ? " " : "\n\n", token);
                    break;
                case Word.Table table:
                    foreach (var row in table.Elements<Word.TableRow>())
                    {
                        foreach (var cell in row.Elements<Word.TableCell>())
                        {
                            WriteBlocks(cell, result, token, depth + 1, inCell: true);
                            result.Append("\t", token);
                        }
                        result.Append(inCell ? " " : "\n", token);
                    }
                    result.Append(inCell ? " " : "\n", token);
                    break;
                case Word.SdtBlock content:
                    WriteBlocks(content, result, token, depth + 1, inCell);
                    break;
                case Word.SdtContentBlock block:
                    WriteBlocks(block, result, token, depth + 1, inCell);
                    break;
            }
        }
    }

    private static void WriteParagraph(Word.Paragraph paragraph, DocumentTextBuffer result, CancellationToken token)
    {
        foreach (var item in paragraph.Descendants())
        {
            token.ThrowIfCancellationRequested();
            switch (item)
            {
                case Word.Text text:
                    result.Append(text.Text, token);
                    break;
                case Word.Break or Word.CarriageReturn:
                    result.Append("\n", token);
                    break;
                case Word.TabChar:
                    result.Append("\t", token);
                    break;
            }
        }
    }
}

internal sealed class DocumentTextBuffer(int maxCharacters)
{
    private readonly StringBuilder text = new();
    private int lineBreaks;
    private char horizontal;
    private bool afterCarriageReturn;

    internal void Append(string segment, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var character in segment)
        {
            switch (character)
            {
                case '\r':
                    lineBreaks = Math.Min(lineBreaks + 1, 2);
                    horizontal = default;
                    afterCarriageReturn = true;
                    continue;
                case '\n':
                    if (!afterCarriageReturn) lineBreaks = Math.Min(lineBreaks + 1, 2);
                    horizontal = default;
                    break;
                case '\t':
                    horizontal = '\t';
                    break;
                default:
                    if (char.IsControl(character)) break;
                    if (char.IsWhiteSpace(character))
                    {
                        if (horizontal == default) horizontal = ' ';
                        break;
                    }

                    var separatorLength = text.Length == 0 ? 0 : lineBreaks > 0 ? lineBreaks : horizontal == default ? 0 : 1;
                    if (text.Length + separatorLength + 1 > maxCharacters) throw DocumentError.Limits();
                    if (separatorLength != 0)
                    {
                        if (lineBreaks > 0) text.Append('\n', lineBreaks);
                        else text.Append(horizontal);
                    }
                    text.Append(character);
                    lineBreaks = 0;
                    horizontal = default;
                    break;
            }
            afterCarriageReturn = false;
        }
    }

    public override string ToString() => text.ToString();
}
