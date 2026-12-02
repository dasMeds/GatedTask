using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace GatedTask.Infrastructure.Storage;

/// <summary>
/// Extracted text representation of a single page inside an uploaded PDF proof artifact.
/// </summary>
public sealed record PdfPagePreview(int PageNumber, string Text);

/// <summary>
/// Structured PDF preview payload enabling offline in-browser text selection, highlighting, and commenting.
/// </summary>
public sealed record PdfDocumentPreview(
    string FileName,
    int PageCount,
    IReadOnlyList<PdfPagePreview> Pages);

/// <summary>
/// Lightweight offline PDF text extractor backed by <c>UglyToad.PdfPig</c>.
/// </summary>
public static class PdfPreviewExtractor
{
    private const int MaxPages = 40;
    private const int MaxTotalChars = 400_000;

    /// <summary>
    /// Extracts ordered page text blocks from <paramref name="pdfStream"/> for inline highlighting.
    /// </summary>
    public static PdfDocumentPreview Extract(Stream pdfStream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);

        using var document = PdfDocument.Open(pdfStream);
        var pages = new List<PdfPagePreview>();
        var totalChars = 0;

        foreach (var page in document.GetPages())
        {
            if (pages.Count >= MaxPages || totalChars >= MaxTotalChars)
            {
                break;
            }

            var rawText = ExtractReadablePageText(page);
            var cleaned = NormalizePdfText(rawText);
            totalChars += cleaned.Length;
            pages.Add(new PdfPagePreview(page.Number, cleaned));
        }

        return new PdfDocumentPreview(fileName, document.NumberOfPages, pages);
    }

    private static string ExtractReadablePageText(Page page)
    {
        var words = page.GetWords().ToList();
        if (words.Count == 0)
        {
            return page.Text ?? string.Empty;
        }

        // Group words by approximate visual line (descending Y in PDF coordinate space, left-to-right X).
        var lines = new List<List<Word>>();
        var sorted = words
            .OrderByDescending(w => w.BoundingBox.Bottom)
            .ThenBy(w => w.BoundingBox.Left)
            .ToList();

        foreach (var word in sorted)
        {
            var matchedLine = lines.FirstOrDefault(line =>
                Math.Abs(line[0].BoundingBox.Bottom - word.BoundingBox.Bottom) <= 4.5);

            if (matchedLine is null)
            {
                lines.Add([word]);
            }
            else
            {
                matchedLine.Add(word);
            }
        }

        var lineStrings = lines
            .OrderByDescending(line => line[0].BoundingBox.Bottom)
            .Select(line => string.Join(" ", line.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));

        var combined = string.Join("\n", lineStrings);
        return string.IsNullOrWhiteSpace(combined) ? (page.Text ?? string.Empty) : combined;
    }

    private static string NormalizePdfText(string raw)
    {
        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n')
            .Select(l => l.TrimEnd())
            .ToList();
        return string.Join("\n", lines).Trim();
    }
}
