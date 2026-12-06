using System.IO.Compression;
using System.Text;
using GatedTask.Core.Interfaces;
using GatedTask.Core.Services;

namespace GatedTask.Infrastructure.Storage;

/// <summary>
/// Metadata descriptor for a single file or folder inside an uploaded <c>.zip</c> proof archive.
/// </summary>
public sealed record ZipArchiveEntryInfo(
    string FullPath,
    string Name,
    string Directory,
    long CompressedBytes,
    long UncompressedBytes,
    bool IsDirectory,
    string PreviewKind,
    string? Language,
    string? LanguageDisplayName,
    int Depth = 0)
{
    /// <summary>Canonical archive-relative path alias for frontend tree consumers.</summary>
    public string Path => FullPath;

    /// <summary>Canonical uncompressed size alias (or recursive folder size) in bytes.</summary>
    public long SizeBytes => UncompressedBytes;
}

/// <summary>
/// In-memory preview payload for a selected entry inside a <c>.zip</c> archive (never extracted to disk).
/// </summary>
public sealed record ZipEntryPreviewResult(
    string FullPath,
    string Name,
    long UncompressedBytes,
    string PreviewKind,
    string? Language,
    string? LanguageDisplayName,
    string? ContentText,
    DocxDocumentPreview? DocxPreview,
    PdfDocumentPreview? PdfPreview = null);

/// <summary>
/// Inspects <c>.zip</c> proof archives read-only via <see cref="ZipArchive"/> without extracting files to disk.
/// </summary>
public static class ZipArchiveInspector
{
    private const int MaxListedEntries = 500;
    private const int MaxTextEntryBytes = 512 * 1024;
    private const long MaxBinaryEntryBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Lists files (and optionally synthesized directory nodes) inside <paramref name="zipStream"/>
    /// sorted cleanly in archive tree order without extracting files to disk.
    /// </summary>
    public static IReadOnlyList<ZipArchiveEntryInfo> ListEntries(Stream zipStream, bool includeDirectories = false)
    {
        ArgumentNullException.ThrowIfNull(zipStream);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw new DomainValidationException($"Uploaded ZIP archive could not be read: {ex.Message}");
        }

        using (archive)
        {
            var files = new List<ZipArchiveEntryInfo>();
            var explicitDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in archive.Entries.Take(MaxListedEntries))
            {
                var normalizedPath = NormalizeEntryPath(entry.FullName);
                if (string.IsNullOrEmpty(normalizedPath))
                {
                    continue;
                }

                var isDir = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
                if (isDir)
                {
                    explicitDirectories.Add(normalizedPath.TrimEnd('/'));
                    continue;
                }

                var name = System.IO.Path.GetFileName(normalizedPath);
                var dir = System.IO.Path.GetDirectoryName(normalizedPath)?.Replace('\\', '/') ?? string.Empty;
                var depth = string.IsNullOrEmpty(dir) ? 0 : dir.Split('/').Length;
                var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
                var previewKind = ClassifyPreviewKind(ext);

                string? langKey = null;
                string? langLabel = null;
                if (previewKind == "code")
                {
                    var detected = CodeLanguageDetector.Detect(name, null);
                    langKey = detected.Key;
                    langLabel = detected.DisplayName;
                }

                files.Add(new ZipArchiveEntryInfo(
                    normalizedPath,
                    name,
                    dir,
                    entry.CompressedLength,
                    entry.Length,
                    false,
                    previewKind,
                    langKey,
                    langLabel,
                    depth));
            }

            if (!includeDirectories)
            {
                return files
                    .OrderBy(e => e.Directory, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            return BuildHierarchicalEntries(files, explicitDirectories);
        }
    }

    private static IReadOnlyList<ZipArchiveEntryInfo> BuildHierarchicalEntries(
        IReadOnlyList<ZipArchiveEntryInfo> files,
        HashSet<string> explicitDirectories)
    {
        var folderSet = new HashSet<string>(explicitDirectories, StringComparer.OrdinalIgnoreCase);
        var folderTotals = new Dictionary<string, (long Compressed, long Uncompressed)>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            if (string.IsNullOrEmpty(file.Directory)) continue;
            var parts = file.Directory.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var running = string.Empty;
            for (var i = 0; i < parts.Length; i++)
            {
                running = i == 0 ? parts[0] : $"{running}/{parts[i]}";
                folderSet.Add(running);
                folderTotals.TryGetValue(running, out var current);
                folderTotals[running] = (current.Compressed + file.CompressedBytes, current.Uncompressed + file.UncompressedBytes);
            }
        }

        // Also ensure parent folders exist for empty explicit directories.
        foreach (var dir in folderSet.ToList())
        {
            var parts = dir.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var running = string.Empty;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                running = i == 0 ? parts[0] : $"{running}/{parts[i]}";
                folderSet.Add(running);
            }
        }

        var allNodes = new List<ZipArchiveEntryInfo>();
        foreach (var folderPath in folderSet)
        {
            var slashIdx = folderPath.LastIndexOf('/');
            var parentDir = slashIdx >= 0 ? folderPath[..slashIdx] : string.Empty;
            var folderName = slashIdx >= 0 ? folderPath[(slashIdx + 1)..] : folderPath;
            var depth = folderPath.Split('/').Length - 1;
            folderTotals.TryGetValue(folderPath, out var totals);

            allNodes.Add(new ZipArchiveEntryInfo(
                folderPath,
                folderName,
                parentDir,
                totals.Compressed,
                totals.Uncompressed,
                true,
                "folder",
                null,
                null,
                depth));
        }

        allNodes.AddRange(files);

        var childrenByParent = allNodes
            .GroupBy(n => n.Directory, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.IsDirectory)
                    .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var ordered = new List<ZipArchiveEntryInfo>(allNodes.Count);
        void Traverse(string parentDir)
        {
            if (!childrenByParent.TryGetValue(parentDir, out var children)) return;
            foreach (var child in children)
            {
                ordered.Add(child);
                if (child.IsDirectory)
                {
                    Traverse(child.FullPath);
                }
            }
        }

        Traverse(string.Empty);
        return ordered;
    }

    /// <summary>
    /// Reads and decodes a single entry from <paramref name="zipStream"/> into a preview payload.
    /// </summary>
    public static async Task<ZipEntryPreviewResult> ReadEntryPreviewAsync(
        Stream zipStream,
        string requestedPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        var targetPath = NormalizeEntryPath(requestedPath);
        if (string.IsNullOrEmpty(targetPath))
        {
            throw new DomainValidationException("A valid ZIP entry path is required.");
        }

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.Entries.FirstOrDefault(e =>
            string.Equals(NormalizeEntryPath(e.FullName), targetPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new ResourceNotFoundException($"Archive entry '{targetPath}' was not found.");

        if (entry.Length > MaxBinaryEntryBytes)
        {
            throw new DomainValidationException($"Archive entry '{entry.Name}' exceeds the 10 MB inline preview limit.");
        }

        var ext = Path.GetExtension(entry.Name).ToLowerInvariant();
        var previewKind = ClassifyPreviewKind(ext);

        if (previewKind == "docx")
        {
            await using var entryStream = entry.Open();
            using var ms = new MemoryStream();
            await entryStream.CopyToAsync(ms, cancellationToken);
            ms.Position = 0;
            var docx = DocxPreviewExtractor.Extract(ms, entry.Name);
            return new ZipEntryPreviewResult(targetPath, entry.Name, entry.Length, "docx", null, null, null, docx);
        }

        if (previewKind == "text")
        {
            await using var entryStream = entry.Open();
            using var documentStream = new MemoryStream();
            await entryStream.CopyToAsync(documentStream, cancellationToken);
            documentStream.Position = 0;
            var officeText = DocumentTextPreviewExtractor.Extract(documentStream, entry.Name);
            return new ZipEntryPreviewResult(targetPath, entry.Name, entry.Length, "text", null, null, officeText, null);
        }

        if (Path.GetExtension(entry.Name).Equals(".doc", StringComparison.OrdinalIgnoreCase))
        {
            return new ZipEntryPreviewResult(targetPath, entry.Name, entry.Length, "binary", null, null, null, null);
        }

        if (previewKind == "pdf")
        {
            PdfDocumentPreview? pdfPreview = null;
            try
            {
                await using var entryStream = entry.Open();
                using var ms = new MemoryStream();
                await entryStream.CopyToAsync(ms, cancellationToken);
                ms.Position = 0;
                pdfPreview = PdfPreviewExtractor.Extract(ms, entry.Name);
            }
            catch
            {
                // Fall back to embedded PDF viewer when text extraction is unavailable.
            }

            return new ZipEntryPreviewResult(targetPath, entry.Name, entry.Length, "pdf", null, null, null, null, pdfPreview);
        }

        if (previewKind == "image")
        {
            return new ZipEntryPreviewResult(targetPath, entry.Name, entry.Length, "image", null, null, null, null);
        }

        // Read bounded bytes for code/text or unknown extension UTF-8 sniff.
        await using var stream = entry.Open();
        using var bufferStream = new MemoryStream();
        var buffer = new byte[16384];
        int totalRead = 0;
        while (totalRead < MaxTextEntryBytes)
        {
            var toRead = Math.Min(buffer.Length, MaxTextEntryBytes - totalRead);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
            if (read == 0) break;
            await bufferStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            totalRead += read;
        }

        var bytes = bufferStream.ToArray();
        if (previewKind == "binary" && LooksLikeBinary(bytes))
        {
            return new ZipEntryPreviewResult(targetPath, entry.Name, entry.Length, "binary", null, null, null, null);
        }

        var text = Encoding.UTF8.GetString(bytes);
        if (entry.Length > MaxTextEntryBytes)
        {
            text += "\n\n... (preview truncated at 512 KB)";
        }

        var detected = CodeLanguageDetector.Detect(entry.Name, text);
        return new ZipEntryPreviewResult(
            targetPath,
            entry.Name,
            entry.Length,
            "code",
            detected.Key,
            detected.DisplayName,
            text,
            null);
    }

    /// <summary>
    /// Copies the raw bytes of a binary image or PDF entry from <paramref name="zipStream"/> into a memory stream.
    /// </summary>
    public static async Task<(MemoryStream Stream, string FileName, string ContentType)> ReadEntryBinaryAsync(
        Stream zipStream,
        string requestedPath,
        CancellationToken cancellationToken = default)
    {
        var targetPath = NormalizeEntryPath(requestedPath);
        if (string.IsNullOrEmpty(targetPath))
        {
            throw new DomainValidationException("A valid ZIP entry path is required.");
        }

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.Entries.FirstOrDefault(e =>
            string.Equals(NormalizeEntryPath(e.FullName), targetPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new ResourceNotFoundException($"Archive entry '{targetPath}' was not found.");

        if (entry.Length > MaxBinaryEntryBytes)
        {
            throw new DomainValidationException("Archive entry exceeds 10 MB limit.");
        }

        var ms = new MemoryStream();
        await using var entryStream = entry.Open();
        await entryStream.CopyToAsync(ms, cancellationToken);
        ms.Position = 0;

        var ext = Path.GetExtension(entry.Name).ToLowerInvariant();
        var contentType = ext switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "application/octet-stream"
        };

        return (ms, entry.Name, contentType);
    }

    private static string ClassifyPreviewKind(string ext)
    {
        if (ext == ".pdf") return "pdf";
        if (ext == ".docx") return "docx";
        if (ext is ".rtf" or ".xlsx" or ".pptx") return "text";
        if (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif") return "image";
        if (CodeLanguageDetector.IsCodeOrTextExtension(ext)) return "code";
        return "binary";
    }

    private static bool LooksLikeBinary(byte[] bytes)
    {
        var checkLen = Math.Min(bytes.Length, 4096);
        for (var i = 0; i < checkLen; i++)
        {
            if (bytes[i] == 0) return true;
        }
        return false;
    }

    private static string NormalizeEntryPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var normalized = raw.Replace('\\', '/').TrimStart('/');
        if (normalized.Contains("..", StringComparison.Ordinal))
        {
            return string.Empty;
        }
        return normalized;
    }
}
