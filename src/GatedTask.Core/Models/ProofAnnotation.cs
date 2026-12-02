using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents a persisted highlight span or anchored reviewer/contributor comment on a <see cref="ProofSubmission"/>.
/// </summary>
public sealed class ProofAnnotation
{
    private static readonly HashSet<string> AllowedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        "yellow",
        "green",
        "blue",
        "pink"
    };

    /// <summary>Unique identifier of the annotation.</summary>
    public Guid Id { get; private set; }

    /// <summary>Foreign key referencing the annotated <see cref="ProofSubmission"/>.</summary>
    public Guid SubmissionId { get; private set; }

    /// <summary>Foreign key referencing the owning <see cref="GroupTask"/>.</summary>
    public Guid TaskId { get; private set; }

    /// <summary>Identifier of the <see cref="GroupMember"/> who created the annotation.</summary>
    public Guid AuthorMemberId { get; private set; }

    /// <summary>Display name of the author at creation time.</summary>
    public string AuthorName { get; private set; }

    /// <summary>Annotation category: "highlight" or "comment".</summary>
    public string AnnotationKind { get; private set; }

    /// <summary>Highlight palette key: yellow, green, blue, or pink.</summary>
    public string HighlightColor { get; private set; }

    /// <summary>Highlighted text excerpt from PDF or DOCX proof content, if anchored.</summary>
    public string? SelectedText { get; private set; }

    /// <summary>Optional zero-based page number or DOCX block index where the selection occurred.</summary>
    public int? PageOrBlockIndex { get; private set; }

    /// <summary>Optional character start offset inside the anchored block/page.</summary>
    public int? StartOffset { get; private set; }

    /// <summary>Optional character end offset inside the anchored block/page.</summary>
    public int? EndOffset { get; private set; }

    /// <summary>Optional comment attached to a highlight, or main body of a standalone comment.</summary>
    public string? CommentBody { get; private set; }

    /// <summary>UTC timestamp when the annotation was created.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Initializes a validated <see cref="ProofAnnotation"/> domain instance.</summary>
    public ProofAnnotation(
        Guid id,
        Guid submissionId,
        Guid taskId,
        Guid authorMemberId,
        string authorName,
        string annotationKind,
        string highlightColor = "yellow",
        string? selectedText = null,
        int? pageOrBlockIndex = null,
        int? startOffset = null,
        int? endOffset = null,
        string? commentBody = null,
        DateTime? createdAtUtc = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("Annotation ID cannot be empty.");
        if (submissionId == Guid.Empty) throw new DomainValidationException("Submission ID is required.");
        if (taskId == Guid.Empty) throw new DomainValidationException("Task ID is required.");
        if (authorMemberId == Guid.Empty) throw new DomainValidationException("Author member ID is required.");

        var cleanKind = string.Equals(annotationKind?.Trim(), "highlight", StringComparison.OrdinalIgnoreCase)
            ? "highlight"
            : "comment";

        var cleanSelected = string.IsNullOrWhiteSpace(selectedText) ? null : selectedText.Trim();
        var cleanComment = string.IsNullOrWhiteSpace(commentBody) ? null : commentBody.Trim();

        if (cleanKind == "highlight" && cleanSelected is null)
        {
            throw new DomainValidationException("Selected text is required when creating a highlight.");
        }

        if (cleanKind == "comment" && cleanComment is null && cleanSelected is null)
        {
            throw new DomainValidationException("Comment body cannot be empty.");
        }

        var normalizedColor = AllowedColors.FirstOrDefault(c => string.Equals(c, highlightColor?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? "yellow";

        Id = id;
        SubmissionId = submissionId;
        TaskId = taskId;
        AuthorMemberId = authorMemberId;
        AuthorName = string.IsNullOrWhiteSpace(authorName) ? "Team Member" : authorName.Trim();
        AnnotationKind = cleanKind;
        HighlightColor = normalizedColor;
        SelectedText = cleanSelected;
        PageOrBlockIndex = pageOrBlockIndex;
        StartOffset = startOffset;
        EndOffset = endOffset;
        CommentBody = cleanComment;
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>Factory method creating a new highlight or anchored comment with generated ID.</summary>
    public static ProofAnnotation Create(
        Guid submissionId,
        Guid taskId,
        Guid authorMemberId,
        string authorName,
        string annotationKind,
        string highlightColor = "yellow",
        string? selectedText = null,
        int? pageOrBlockIndex = null,
        int? startOffset = null,
        int? endOffset = null,
        string? commentBody = null)
        => new(
            Guid.NewGuid(),
            submissionId,
            taskId,
            authorMemberId,
            authorName,
            annotationKind,
            highlightColor,
            selectedText,
            pageOrBlockIndex,
            startOffset,
            endOffset,
            commentBody,
            DateTime.UtcNow);
}
