using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents an optional reference file or cover photo attached to a <see cref="GroupTask"/>
/// for starter context (distinct from <see cref="ProofSubmission"/> completion proofs).
/// </summary>
public sealed class TaskAttachment
{
    private static readonly HashSet<string> CoverImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif"
    };

    /// <summary>Unique identifier of the task attachment.</summary>
    public Guid Id { get; private set; }

    /// <summary>Parent task ID.</summary>
    public Guid TaskId { get; private set; }

    /// <summary>Attachment category: <c>"reference"</c> or <c>"cover"</c>.</summary>
    public string AttachmentKind { get; private set; }

    /// <summary>Original display filename of the uploaded artifact.</summary>
    public string FileName { get; private set; }

    /// <summary>Safe relative storage key managed by <see cref="IProofStorage"/>.</summary>
    public string StoredFilePath { get; private set; }

    /// <summary>Resolved MIME content type.</summary>
    public string ContentType { get; private set; }

    /// <summary>Uploaded file size in bytes.</summary>
    public long FileSizeBytes { get; private set; }

    /// <summary>Optional member who attached the file or cover image.</summary>
    public Guid? UploadedByMemberId { get; private set; }

    /// <summary>Display name of the uploader.</summary>
    public string UploadedByName { get; private set; }

    /// <summary>UTC timestamp when the attachment was created.</summary>
    public DateTime UploadedAtUtc { get; private set; }

    /// <summary>
    /// Initializes a validated <see cref="TaskAttachment"/> domain instance.
    /// </summary>
    public TaskAttachment(
        Guid id,
        Guid taskId,
        string attachmentKind,
        string fileName,
        string storedFilePath,
        string contentType,
        long fileSizeBytes,
        Guid? uploadedByMemberId = null,
        string? uploadedByName = null,
        DateTime? uploadedAtUtc = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("Attachment ID cannot be empty.");
        if (taskId == Guid.Empty) throw new DomainValidationException("Task ID is required.");

        var normalizedKind = string.Equals(attachmentKind?.Trim(), "cover", StringComparison.OrdinalIgnoreCase)
            ? "cover"
            : "reference";

        var cleanFileName = (fileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanFileName))
        {
            throw new DomainValidationException("Attachment filename is required.");
        }

        if (string.IsNullOrWhiteSpace(storedFilePath))
        {
            throw new DomainValidationException("Stored file path is required.");
        }

        if (fileSizeBytes <= 0)
        {
            throw new DomainValidationException("Attachment file size must be greater than zero bytes.");
        }

        if (normalizedKind == "cover" && !IsCoverImageExtension(Path.GetExtension(cleanFileName)))
        {
            throw new DomainValidationException("Cover photo must be a .png, .jpg, .jpeg, .webp, or .gif image.");
        }

        Id = id;
        TaskId = taskId;
        AttachmentKind = normalizedKind;
        FileName = cleanFileName;
        StoredFilePath = storedFilePath.Trim();
        ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Trim();
        FileSizeBytes = fileSizeBytes;
        UploadedByMemberId = uploadedByMemberId;
        UploadedByName = string.IsNullOrWhiteSpace(uploadedByName) ? "Team Member" : uploadedByName.Trim();
        UploadedAtUtc = uploadedAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>Returns true when <paramref name="extension"/> is an allowed cover image extension.</summary>
    public static bool IsCoverImageExtension(string? extension)
        => !string.IsNullOrWhiteSpace(extension) && CoverImageExtensions.Contains(extension.Trim());

    /// <summary>Creates a reference context file attachment for a task.</summary>
    public static TaskAttachment CreateReference(
        Guid taskId,
        string fileName,
        string storedFilePath,
        string contentType,
        long fileSizeBytes,
        Guid? uploadedByMemberId = null,
        string? uploadedByName = null)
        => new(Guid.NewGuid(), taskId, "reference", fileName, storedFilePath, contentType, fileSizeBytes, uploadedByMemberId, uploadedByName, DateTime.UtcNow);

    /// <summary>Creates a cover photo attachment for a task.</summary>
    public static TaskAttachment CreateCover(
        Guid taskId,
        string fileName,
        string storedFilePath,
        string contentType,
        long fileSizeBytes,
        Guid? uploadedByMemberId = null,
        string? uploadedByName = null)
        => new(Guid.NewGuid(), taskId, "cover", fileName, storedFilePath, contentType, fileSizeBytes, uploadedByMemberId, uploadedByName, DateTime.UtcNow);
}
