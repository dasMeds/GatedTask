using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace GatedTask.Infrastructure.Storage;

/// <summary>Extracts readable text from supported rich-text and Open XML office documents.</summary>
public static class DocumentTextPreviewExtractor
{
    private const int MaxPreviewCharacters = 400_000;

    /// <summary>Reads a bounded plain-text preview from the supplied document stream.</summary>
    public static string Extract(Stream stream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var text = extension switch
        {
            ".rtf" => ExtractRtf(stream),
            ".html" or ".htm" => ExtractHtml(stream),
            ".xlsx" => ExtractSpreadsheet(stream),
            ".pptx" => ExtractPresentation(stream),
            _ => throw new NotSupportedException($"Text preview is not supported for '{extension}'.")
        };
        return text.Length <= MaxPreviewCharacters ? text : text[..MaxPreviewCharacters] + "\n\n... (preview truncated)";
    }

    private static string ExtractRtf(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var rtf = reader.ReadToEnd();
        var text = Regex.Replace(rtf, @"\{\\\*?\\(?:fonttbl|colortbl|stylesheet|info|pict|object|header|footer|generator)[^{}]*\}", string.Empty, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\\'([0-9a-f]{2})", match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString(), RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\\u(-?\d+)\??", match =>
        {
            var value = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            return ((char)(value < 0 ? value + 65536 : value)).ToString();
        });
        text = Regex.Replace(text, @"\\(?:par|line|row)\b ?|\\tab\b ?", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\\[a-zA-Z]+-?\d* ?", string.Empty);
        text = Regex.Replace(text, @"\\([\\{}])", "$1");
        text = text.Replace("{", string.Empty).Replace("}", string.Empty);
        return Regex.Replace(text, @"[ \t]+\n", "\n").Trim();
    }

    private static string ExtractHtml(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var html = reader.ReadToEnd();
        html = Regex.Replace(html, @"<(script|style)\b[^>]*>[\s\S]*?</\1\s*>", " ", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"</?(?:br|p|div|li|tr|h[1-6])\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<[^>]+>", " ");
        html = WebUtility.HtmlDecode(html);
        return Regex.Replace(html, @"[ \t]+\n|\n[ \t]+", "\n").Trim();
    }

    private static string ExtractSpreadsheet(Stream stream)
    {
        using var workbook = SpreadsheetDocument.Open(stream, false);
        var workbookPart = workbook.WorkbookPart
            ?? throw new InvalidDataException("Spreadsheet workbook data is missing.");
        var sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable?
            .Elements<S.SharedStringItem>().Select(item => item.InnerText).ToArray() ?? Array.Empty<string>();
        var workbookRoot = workbookPart.Workbook
            ?? throw new InvalidDataException("Spreadsheet workbook data is missing.");
        var sheets = workbookRoot.Sheets;
        if (sheets is null) return string.Empty;
        var output = new StringBuilder();

        foreach (var sheet in sheets.Elements<S.Sheet>())
        {
            var relationshipId = sheet.Id?.Value;
            if (string.IsNullOrWhiteSpace(relationshipId) ||
                workbookPart.GetPartById(relationshipId) is not WorksheetPart worksheetPart)
            {
                continue;
            }
            var worksheet = worksheetPart.Worksheet;
            if (worksheet is null) continue;

            output.AppendLine(sheet.Name?.Value ?? "Sheet");
            foreach (var row in worksheet.Descendants<S.Row>())
            {
                var values = row.Elements<S.Cell>()
                    .Select(cell => ReadCellValue(cell, sharedStrings));
                output.AppendLine(string.Join("\t", values));
                if (output.Length >= MaxPreviewCharacters) return output.ToString();
            }
        }

        return output.ToString().Trim();
    }

    private static string ReadCellValue(S.Cell cell, IReadOnlyList<string> sharedStrings)
    {
        if (cell.DataType?.Value == S.CellValues.SharedString &&
            int.TryParse(cell.CellValue?.Text, out var index) &&
            index >= 0 && index < sharedStrings.Count)
        {
            return sharedStrings[index];
        }

        return cell.InlineString?.InnerText ?? cell.CellValue?.Text ?? string.Empty;
    }

    private static string ExtractPresentation(Stream stream)
    {
        using var presentation = PresentationDocument.Open(stream, false);
        var presentationPart = presentation.PresentationPart
            ?? throw new InvalidDataException("Presentation data is missing.");
        var output = new StringBuilder();
        var presentationRoot = presentationPart.Presentation
            ?? throw new InvalidDataException("Presentation data is missing.");
        var slideIds = presentationRoot.SlideIdList;
        if (slideIds is null) return string.Empty;
        foreach (var slideId in slideIds.Elements<P.SlideId>())
        {
            var relationshipId = slideId.RelationshipId?.Value;
            if (string.IsNullOrWhiteSpace(relationshipId) ||
                presentationPart.GetPartById(relationshipId) is not SlidePart slidePart)
            {
                continue;
            }
            var slide = slidePart.Slide;
            if (slide is null) continue;

            foreach (var paragraph in slide.Descendants<D.Paragraph>())
            {
                var line = string.Concat(paragraph.Descendants<D.Text>().Select(item => item.Text));
                if (!string.IsNullOrWhiteSpace(line)) output.AppendLine(line);
            }
            output.AppendLine();
            if (output.Length >= MaxPreviewCharacters) return output.ToString();
        }

        return output.ToString().Trim();
    }
}
