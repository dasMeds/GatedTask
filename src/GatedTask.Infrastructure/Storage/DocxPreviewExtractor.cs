using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace GatedTask.Infrastructure.Storage;

/// <summary>
/// Represents a single structured block (heading, paragraph, or table) extracted from a <c>.docx</c> document.
/// </summary>
public sealed record DocxPreviewBlock(
    string BlockType,
    int HeadingLevel,
    string? Text,
    IReadOnlyList<IReadOnlyList<string>>? Rows);

/// <summary>
/// Structured preview payload extracted from an uploaded Word (<c>.docx</c>) proof artifact.
/// </summary>
public sealed record DocxDocumentPreview(
    string FileName,
    int ParagraphCount,
    int TableCount,
    IReadOnlyList<DocxPreviewBlock> Blocks);

/// <summary>
/// Lightweight <c>.docx</c> reader backed by <c>DocumentFormat.OpenXml</c> that extracts
/// headings, paragraphs, and tables for safe in-browser review without requiring file downloads.
/// </summary>
public static class DocxPreviewExtractor
{
    private const int MaxBlocks = 250;

    /// <summary>
    /// Reads <paramref name="docxStream"/> and extracts ordered document blocks up to a safe display cap.
    /// </summary>
    public static DocxDocumentPreview Extract(Stream docxStream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(docxStream);

        using var document = WordprocessingDocument.Open(docxStream, isEditable: false);
        var body = document.MainDocumentPart?.Document?.Body;
        if (body is null)
        {
            return new DocxDocumentPreview(fileName, 0, 0, Array.Empty<DocxPreviewBlock>());
        }

        var blocks = new List<DocxPreviewBlock>();
        var paragraphCount = 0;
        var tableCount = 0;

        foreach (var child in body.ChildElements)
        {
            if (blocks.Count >= MaxBlocks)
            {
                break;
            }

            if (child is Paragraph paragraph)
            {
                var text = paragraph.InnerText.Trim();
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                paragraphCount++;
                var headingLevel = ResolveHeadingLevel(paragraph);
                var blockType = headingLevel > 0 ? "heading" : "paragraph";
                blocks.Add(new DocxPreviewBlock(blockType, headingLevel, text, null));
            }
            else if (child is Table table)
            {
                var rows = new List<IReadOnlyList<string>>();
                foreach (var row in table.Elements<TableRow>())
                {
                    var cells = row.Elements<TableCell>()
                        .Select(cell => string.Join(" ", cell.Descendants<Text>().Select(t => t.Text)).Trim())
                        .ToList();
                    rows.Add(cells);
                }

                if (rows.Count > 0)
                {
                    tableCount++;
                    blocks.Add(new DocxPreviewBlock("table", 0, null, rows));
                }
            }
        }

        return new DocxDocumentPreview(fileName, paragraphCount, tableCount, blocks);
    }

    private static int ResolveHeadingLevel(Paragraph paragraph)
    {
        var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        if (string.IsNullOrWhiteSpace(styleId))
        {
            return 0;
        }

        if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleId.AsSpan("Heading".Length), out var level) &&
            level is >= 1 and <= 4)
        {
            return level;
        }

        if (string.Equals(styleId, "Title", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (string.Equals(styleId, "Subtitle", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return 0;
    }
}
