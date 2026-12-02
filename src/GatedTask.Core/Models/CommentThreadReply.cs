using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents a persisted discussion reply inside a comment thread opened from either a
/// <see cref="ProofAnnotation"/> or an activity <see cref="TimelineEvent"/>, optionally carrying
/// an uploaded supporting file and/or a clickable module reference.
/// </summary>
public sealed class CommentThreadReply
{
    /// <summary>Unique identifier of the reply.</summary>
    public Guid Id { get; private set; }

    /// <summary>Identifier of the parent annotation or timeline event that owns this thread.</summary>
    public Guid ThreadRootId { get; private set; }

    /// <summary>Thread anchor type ("annotation" or "timeline").</summary>
    public string ThreadKind { get; private set; }

    /// <summary>Identifier of the owning <see cref="GroupTask"/>.</summary>
    public Guid TaskId { get; private set; }

    /// <summary>Optional <see cref="ProofSubmission"/> identifier when anchored on a proof comment.</summary>
    public Guid? SubmissionId { get; private set; }

    /// <summary>Optional group member identifier of the reply author.</summary>
    public Guid? AuthorMemberId { get; private set; }

    /// <summary>Display name of the reply author.</summary>
    public string AuthorName { get; private set; }

    /// <summary>Optional text body of the reply.</summary>
    public string? MessageBody { get; private set; }

    /// <summary>Original file name of an optional uploaded supporting file.</summary>
    public string? AttachmentFileName { get; private set; }

    /// <summary>Relative storage path of the uploaded reply attachment.</summary>
    public string? AttachmentStoredPath { get; private set; }

    /// <summary>MIME content type of the reply attachment.</summary>
    public string? AttachmentContentType { get; private set; }

    /// <summary>Byte size of the reply attachment.</summary>
    public long? AttachmentSizeBytes { get; private set; }

    /// <summary>Optional detected programming language key for code file attachments.</summary>
    public string? CodeLanguage { get; private set; }

    /// <summary>Optional linked task ID when referencing a module in another task within the Space.</summary>
    public Guid? LinkedTaskId { get; private set; }

    /// <summary>Optional linked <see cref="TaskRequirement"/> ID acting as a clickable module jump chip.</summary>
    public Guid? LinkedRequirementId { get; private set; }

    /// <summary>Captured display label for the linked module/requirement.</summary>
    public string? LinkedModuleTitle { get; private set; }

    /// <summary>UTC creation timestamp of the reply.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// Initializes a validated <see cref="CommentThreadReply"/> domain instance.
    /// </summary>
    public CommentThreadReply(
        Guid id,
        Guid threadRootId,
        string threadKind,
        Guid taskId,
        Guid? submissionId,
        Guid? authorMemberId,
        string authorName,
        string? messageBody,
        string? attachmentFileName = null,
        string? attachmentStoredPath = null,
        string? attachmentContentType = null,
        long? attachmentSizeBytes = null,
        string? codeLanguage = null,
        Guid? linkedTaskId = null,
        Guid? linkedRequirementId = null,
        string? linkedModuleTitle = null,
        DateTime? createdAtUtc = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("Reply ID cannot be empty.");
        if (threadRootId == Guid.Empty) throw new DomainValidationException("Thread root ID is required.");
        if (taskId == Guid.Empty) throw new DomainValidationException("Task ID is required for a thread reply.");

        var normalizedKind = string.Equals(threadKind?.Trim(), "timeline", StringComparison.OrdinalIgnoreCase)
            ? "timeline"
            : "annotation";

        var cleanBody = string.IsNullOrWhiteSpace(messageBody) ? null : messageBody.Trim();
        var cleanFileName = string.IsNullOrWhiteSpace(attachmentFileName) ? null : Path.GetFileName(attachmentFileName.Trim());
        var cleanStoredPath = string.IsNullOrWhiteSpace(attachmentStoredPath) ? null : attachmentStoredPath.Trim();
        var cleanLinkedTitle = string.IsNullOrWhiteSpace(linkedModuleTitle) ? null : linkedModuleTitle.Trim();

        if (cleanBody is null && cleanFileName is null && !linkedRequirementId.HasValue)
        {
            throw new DomainValidationException("Enter a reply message, attach a supporting file, or link a module.");
        }

        if (cleanBody is { Length: > 4000 })
        {
            throw new DomainValidationException("Reply message cannot exceed 4,000 characters.");
        }

        Id = id;
        ThreadRootId = threadRootId;
        ThreadKind = normalizedKind;
        TaskId = taskId;
        SubmissionId = submissionId;
        AuthorMemberId = authorMemberId;
        AuthorName = string.IsNullOrWhiteSpace(authorName) ? "Team Member" : authorName.Trim();
        MessageBody = cleanBody;
        AttachmentFileName = cleanFileName;
        AttachmentStoredPath = cleanStoredPath;
        AttachmentContentType = string.IsNullOrWhiteSpace(attachmentContentType) ? null : attachmentContentType.Trim();
        AttachmentSizeBytes = attachmentSizeBytes;
        CodeLanguage = string.IsNullOrWhiteSpace(codeLanguage) ? null : codeLanguage.Trim().ToLowerInvariant();
        LinkedTaskId = linkedTaskId;
        LinkedRequirementId = linkedRequirementId;
        LinkedModuleTitle = cleanLinkedTitle;
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>Factory method creating a new persisted <see cref="CommentThreadReply"/>.</summary>
    public static CommentThreadReply Create(
        Guid threadRootId,
        string threadKind,
        Guid taskId,
        Guid? submissionId,
        Guid? authorMemberId,
        string authorName,
        string? messageBody,
        string? attachmentFileName = null,
        string? attachmentStoredPath = null,
        string? attachmentContentType = null,
        long? attachmentSizeBytes = null,
        string? codeLanguage = null,
        Guid? linkedTaskId = null,
        Guid? linkedRequirementId = null,
        string? linkedModuleTitle = null) => new(
            Guid.NewGuid(),
            threadRootId,
            threadKind,
            taskId,
            submissionId,
            authorMemberId,
            authorName,
            messageBody,
            attachmentFileName,
            attachmentStoredPath,
            attachmentContentType,
            attachmentSizeBytes,
            codeLanguage,
            linkedTaskId,
            linkedRequirementId,
            linkedModuleTitle,
            DateTime.UtcNow);
}
