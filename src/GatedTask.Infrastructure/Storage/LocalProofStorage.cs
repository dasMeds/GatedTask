using GatedTask.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace GatedTask.Infrastructure.Storage;

/// <summary>
/// Local disk implementation of <see cref="IProofStorage"/> with filename sanitization,
/// path-traversal protection, size bounds, and clean missing-file error handling.
/// </summary>
public sealed class LocalProofStorage : IProofStorage
{
    /// <summary>Hard safety limit (25 MB) protecting disk storage from oversized uploads.</summary>
    public const long HardMaxUploadBytes = 25 * 1024 * 1024;

    private readonly string _rootDirectory;
    private readonly ILogger<LocalProofStorage> _logger;

    /// <summary>
    /// Initializes <see cref="LocalProofStorage"/> rooted at <paramref name="rootDirectory"/>.
    /// </summary>
    public LocalProofStorage(string rootDirectory, ILogger<LocalProofStorage> logger)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Proof storage root directory cannot be empty.", nameof(rootDirectory));
        }

        _rootDirectory = Path.GetFullPath(rootDirectory);
        _logger = logger;
        Directory.CreateDirectory(_rootDirectory);
    }

    /// <inheritdoc />
    public async Task<(string StoredPath, long ByteCount)> SaveFileAsync(
        Guid taskId,
        string originalFileName,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (taskId == Guid.Empty)
        {
            throw new DomainValidationException("Task ID is required when storing a proof file.");
        }

        var safeFileName = SanitizeFileName(originalFileName);
        var relativeFolder = taskId.ToString("N");
        var relativeKey = Path.Combine(relativeFolder, $"{Guid.NewGuid():N}_{safeFileName}");
        var fullTargetPath = ResolveSafeFullPath(relativeKey);

        Directory.CreateDirectory(Path.GetDirectoryName(fullTargetPath)!);

        long totalBytes = 0;
        var buffer = new byte[81920];

        try
        {
            await using var output = new FileStream(fullTargetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                totalBytes += read;
                if (totalBytes > HardMaxUploadBytes)
                {
                    throw new DomainValidationException($"Uploaded file exceeds maximum allowed size of {HardMaxUploadBytes / (1024 * 1024)} MB.");
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            if (totalBytes == 0)
            {
                throw new DomainValidationException("Uploaded file is empty (0 bytes).");
            }
        }
        catch
        {
            // Remove partial or invalid file so failed uploads never leave orphan artifacts on disk.
            if (File.Exists(fullTargetPath))
            {
                File.Delete(fullTargetPath);
            }
            throw;
        }

        _logger.LogInformation("Stored proof file '{FileName}' ({ByteCount} bytes) at '{RelativeKey}'.", safeFileName, totalBytes, relativeKey);
        return (relativeKey.Replace('\\', '/'), totalBytes);
    }

    /// <inheritdoc />
    public Task<Stream> OpenReadAsync(string storedPath, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafeFullPath(storedPath);
        if (!File.Exists(fullPath))
        {
            _logger.LogWarning("Requested proof artifact '{StoredPath}' is missing from disk.", storedPath);
            throw new ResourceNotFoundException("The requested proof file could not be found on disk.");
        }

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult(stream);
    }

    /// <inheritdoc />
    public Task DeleteFileAsync(string storedPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return Task.CompletedTask;
        }

        var fullPath = ResolveSafeFullPath(storedPath);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
            _logger.LogInformation("Deleted stored proof file '{StoredPath}'.", storedPath);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public bool FileExists(string? storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return false;
        }

        try
        {
            var fullPath = ResolveSafeFullPath(storedPath);
            return File.Exists(fullPath);
        }
        catch
        {
            return false;
        }
    }

    private string ResolveSafeFullPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new DomainValidationException("Stored file path cannot be empty.");
        }

        var normalized = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(_rootDirectory, normalized));

        // Guard against directory traversal (../) outside the proof storage root.
        var rootWithSep = _rootDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _rootDirectory
            : _rootDirectory + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException("Invalid file storage path outside proof storage root.");
        }

        return combined;
    }

    private static string SanitizeFileName(string? originalFileName)
    {
        var rawName = Path.GetFileName((originalFileName ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(rawName))
        {
            throw new DomainValidationException("Uploaded file must have a valid filename.");
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var cleaned = new string(rawName.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray());
        return cleaned.Length > 100 ? cleaned[^100..] : cleaned;
    }
}
