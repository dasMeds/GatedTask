using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents a persisted highlight span or anchored reviewer/contributor comment on a <see cref="ProofSubmission"/>.
/// </summary>
public sealed class ProofAnnotation
{
    private static readonly Dictionary<string, string> AllowedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["yellow"] = "#f59e0b",
        ["green"] = "#10b981",
        ["blue"] = "#0ea5e9",
        ["pink"] = "#f43f5e",
        ["amber"] = "#f59e0b",
        ["emerald"] = "#10b981",
        ["sky"] = "#0ea5e9",
        ["rose"] = "#f43f5e",
        ["violet"] = "#8b5cf6",
        ["teal"] = "#14b8a6",
        ["coral"] = "#f97316",
        ["indigo"] = "#6366f1",
        ["#f59e0b"] = "#f59e0b",
        ["#10b981"] = "#10b981",
        ["#0ea5e9"] = "#0ea5e9",
        ["#f43f5e"] = "#f43f5e",
        ["#8b5cf6"] = "#8b5cf6",
        ["#14b8a6"] = "#14b8a6",
        ["#f97316"] = "#f97316",
        ["#6366f1"] = "#6366f1"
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

    /// <summary>Validated highlight color in six-digit hexadecimal form.</summary>
    public string HighlightColor { get; private set; }

    /// <summary>Stable identity of the source file, including an archive entry path when applicable.</summary>
    public string? FileId { get; private set; }

    /// <summary>Source format identifier such as pdf, docx, text, or code.</summary>
    public string? FileType { get; private set; }

    /// <summary>Comment-thread root for this annotation; identical to <see cref="Id"/>.</summary>
    public Guid CommentThreadId { get; private set; }

    /// <summary>One-based source line where a code selection begins.</summary>
    public int? StartLine { get; private set; }

    /// <summary>Zero-based character column where a code selection begins.</summary>
    public int? StartCol { get; private set; }

    /// <summary>One-based source line where a code selection ends.</summary>
    public int? EndLine { get; private set; }

    /// <summary>Zero-based character column where a code selection ends.</summary>
    public int? EndCol { get; private set; }

    /// <summary>Normalized selection rectangles for text-layer pages, serialized as JSON.</summary>
    public string? BoundingRectsJson { get; private set; }

    /// <summary>Highlighted text excerpt from the proof content, if anchored.</summary>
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
        DateTime? createdAtUtc = null,
        string? fileId = null,
        string? fileType = null,
        int? startLine = null,
        int? startCol = null,
        int? endLine = null,
        int? endCol = null,
        string? boundingRectsJson = null,
        Guid? commentThreadId = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("Annotation ID cannot be empty.");
        if (submissionId == Guid.Empty) throw new DomainValidationException("Submission ID is required.");
        if (taskId == Guid.Empty) throw new DomainValidationException("Task ID is required.");
        if (authorMemberId == Guid.Empty) throw new DomainValidationException("Author member ID is required.");

        var cleanKind = string.Equals(annotationKind?.Trim(), "highlight", StringComparison.OrdinalIgnoreCase)
            ? "highlight"
            : "comment";

        var cleanSelected = string.IsNullOrWhiteSpace(selectedText) ? null : selectedText;
        var cleanComment = string.IsNullOrWhiteSpace(commentBody) ? null : commentBody.Trim();

        if (cleanKind == "highlight" && cleanSelected is null)
        {
            throw new DomainValidationException("Selected text is required when creating a highlight.");
        }

        if (cleanKind == "comment" && cleanComment is null && cleanSelected is null)
        {
            throw new DomainValidationException("Comment body cannot be empty.");
        }
        if ((startOffset.HasValue && startOffset.Value < 0) ||
            (endOffset.HasValue && endOffset.Value < 0) ||
            (startOffset.HasValue && endOffset.HasValue && endOffset.Value < startOffset.Value))
        {
            throw new DomainValidationException("Annotation character offsets must be non-negative and ordered.");
        }
        if ((startLine.HasValue && startLine.Value < 1) ||
            (endLine.HasValue && endLine.Value < 1) ||
            (startCol.HasValue && startCol.Value < 0) ||
            (endCol.HasValue && endCol.Value < 0))
        {
            throw new DomainValidationException("Code annotation lines and columns must be non-negative.");
        }
        if (!string.IsNullOrEmpty(fileId) && fileId.Length > 500)
        {
            throw new DomainValidationException("Annotation file identity cannot exceed 500 characters.");
        }
        if (!string.IsNullOrEmpty(fileType) && fileType.Length > 32)
        {
            throw new DomainValidationException("Annotation file type cannot exceed 32 characters.");
        }
        if (!string.IsNullOrEmpty(boundingRectsJson) && boundingRectsJson.Length > 4096)
        {
            throw new DomainValidationException("Annotation selection geometry cannot exceed 4096 characters.");
        }

        var colorCandidate = string.IsNullOrWhiteSpace(highlightColor) ? "yellow" : highlightColor.Trim();
        var normalizedColor = AllowedColors.GetValueOrDefault(colorCandidate, "#f59e0b");

        Id = id;
        SubmissionId = submissionId;
        TaskId = taskId;
        AuthorMemberId = authorMemberId;
        AuthorName = string.IsNullOrWhiteSpace(authorName) ? "Team Member" : authorName.Trim();
        AnnotationKind = cleanKind;
        HighlightColor = normalizedColor;
        FileId = string.IsNullOrWhiteSpace(fileId) ? null : fileId.Trim();
        FileType = string.IsNullOrWhiteSpace(fileType) ? null : fileType.Trim().ToLowerInvariant();
        CommentThreadId = commentThreadId ?? id;
        if (CommentThreadId == Guid.Empty)
        {
            throw new DomainValidationException("Annotation comment thread ID cannot be empty.");
        }
        StartLine = startLine;
        StartCol = startCol;
        EndLine = endLine;
        EndCol = endCol;
        BoundingRectsJson = string.IsNullOrWhiteSpace(boundingRectsJson) ? null : boundingRectsJson;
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
        string? commentBody = null,
        string? fileId = null,
        string? fileType = null,
        int? startLine = null,
        int? startCol = null,
        int? endLine = null,
        int? endCol = null,
        string? boundingRectsJson = null)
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
            DateTime.UtcNow,
            fileId,
            fileType,
            startLine,
            startCol,
            endLine,
            endCol,
            boundingRectsJson);
}
