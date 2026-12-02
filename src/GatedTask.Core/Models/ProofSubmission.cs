using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents a concrete proof artifact submitted by a group member to satisfy a <see cref="TaskRequirement"/>.
/// Supports files, external links, inline code snippets, written notes, and reviewer sign-offs,
/// while preserving prior revision text for line-level diffs and enforcing verification resets on edits.
/// </summary>
public sealed class ProofSubmission
{
    /// <summary>Unique identifier of the proof submission.</summary>
    public Guid Id { get; private set; }

    /// <summary>Foreign key referencing the parent <see cref="GroupTask"/>.</summary>
    public Guid TaskId { get; private set; }

    /// <summary>Foreign key referencing the targeted <see cref="TaskRequirement"/>.</summary>
    public Guid RequirementId { get; private set; }

    /// <summary>Identifier of the <see cref="GroupMember"/> who submitted the proof.</summary>
    public Guid SubmittedByMemberId { get; private set; }

    /// <summary>Targeted requirement category.</summary>
    public RequirementKind Kind { get; private set; }

    /// <summary>Concrete artifact representation (File, Link, CodeSnippet, TextNote, Approval).</summary>
    public ProofArtifactType ArtifactType { get; private set; }

    /// <summary>Optional display title (used for links, code snippets, or custom file labels).</summary>
    public string? Title { get; private set; }

    /// <summary>Programming language extension or key for code snippets (e.g., "cs", "py", "js").</summary>
    public string? CodeLanguage { get; private set; }

    /// <summary>Written evidence body, link/file notes, or code snippet source text.</summary>
    public string? TextContent { get; private set; }

    /// <summary>Prior revision text/code snapshot preserved across edits for GitHub-style diff viewing.</summary>
    public string? PreviousTextContent { get; private set; }

    /// <summary>Absolute URL for link proof submissions.</summary>
    public string? ExternalUrl { get; private set; }

    /// <summary>Original uploaded filename for file proof submissions.</summary>
    public string? OriginalFileName { get; private set; }

    /// <summary>Safe relative storage key managed by <see cref="IProofStorage"/>.</summary>
    public string? StoredFilePath { get; private set; }

    /// <summary>MIME content type of the uploaded file.</summary>
    public string? ContentType { get; private set; }

    /// <summary>Size of the uploaded file in bytes.</summary>
    public long? FileSizeBytes { get; private set; }

    /// <summary>Current verification status of this submission.</summary>
    public ProofVerificationStatus VerificationStatus { get; private set; }

    /// <summary>Member ID of the reviewer who verified or rejected this submission.</summary>
    public Guid? VerifiedByMemberId { get; private set; }

    /// <summary>Optional reviewer feedback or mandatory rejection reason.</summary>
    public string? VerificationNotes { get; private set; }

    /// <summary>UTC timestamp when the submission was initially created.</summary>
    public DateTime SubmittedAtUtc { get; private set; }

    /// <summary>UTC timestamp when the submission was last edited, if applicable.</summary>
    public DateTime? UpdatedAtUtc { get; private set; }

    /// <summary>UTC timestamp when the submission was verified or rejected.</summary>
    public DateTime? VerifiedAtUtc { get; private set; }

    /// <summary>
    /// Initializes a validated <see cref="ProofSubmission"/> instance.
    /// </summary>
    public ProofSubmission(
        Guid id,
        Guid taskId,
        Guid requirementId,
        Guid submittedByMemberId,
        RequirementKind kind,
        string? textContent = null,
        string? externalUrl = null,
        string? originalFileName = null,
        string? storedFilePath = null,
        string? contentType = null,
        long? fileSizeBytes = null,
        ProofVerificationStatus verificationStatus = ProofVerificationStatus.Pending,
        Guid? verifiedByMemberId = null,
        string? verificationNotes = null,
        DateTime? submittedAtUtc = null,
        DateTime? verifiedAtUtc = null,
        ProofArtifactType? artifactType = null,
        string? title = null,
        string? codeLanguage = null,
        string? previousTextContent = null,
        DateTime? updatedAtUtc = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("Submission ID cannot be empty.");
        if (taskId == Guid.Empty) throw new DomainValidationException("Task ID is required.");
        if (requirementId == Guid.Empty) throw new DomainValidationException("Requirement ID is required.");
        if (submittedByMemberId == Guid.Empty) throw new DomainValidationException("Submitter member ID is required.");

        var resolvedArtifactType = artifactType ?? MapDefaultArtifactType(kind);
        ValidatePayloadForArtifact(resolvedArtifactType, textContent, externalUrl, originalFileName, storedFilePath, fileSizeBytes);

        Id = id;
        TaskId = taskId;
        RequirementId = requirementId;
        SubmittedByMemberId = submittedByMemberId;
        Kind = kind;
        ArtifactType = resolvedArtifactType;
        Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        CodeLanguage = string.IsNullOrWhiteSpace(codeLanguage) ? null : codeLanguage.Trim().TrimStart('.').ToLowerInvariant();
        // Preserve exact line indentation for code snippets; trim prose inputs.
        TextContent = resolvedArtifactType == ProofArtifactType.CodeSnippet ? textContent : textContent?.Trim();
        PreviousTextContent = previousTextContent;
        ExternalUrl = externalUrl?.Trim();
        OriginalFileName = originalFileName?.Trim();
        StoredFilePath = storedFilePath?.Trim();
        ContentType = contentType?.Trim();
        FileSizeBytes = fileSizeBytes;
        VerificationStatus = verificationStatus;
        VerifiedByMemberId = verifiedByMemberId;
        VerificationNotes = verificationNotes?.Trim();
        SubmittedAtUtc = submittedAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
        UpdatedAtUtc = updatedAtUtc?.ToUniversalTime();
        VerifiedAtUtc = verifiedAtUtc?.ToUniversalTime();
    }

    /// <summary>Creates a new file proof submission.</summary>
    public static ProofSubmission CreateFileProof(
        Guid taskId,
        Guid requirementId,
        Guid submittedByMemberId,
        string originalFileName,
        string storedFilePath,
        string contentType,
        long fileSizeBytes,
        string? notes = null,
        string? title = null,
        RequirementKind requirementKind = RequirementKind.File,
        string? codeLanguage = null)
        => new(
            Guid.NewGuid(),
            taskId,
            requirementId,
            submittedByMemberId,
            requirementKind,
            textContent: notes,
            originalFileName: originalFileName,
            storedFilePath: storedFilePath,
            contentType: contentType,
            fileSizeBytes: fileSizeBytes,
            artifactType: ProofArtifactType.File,
            title: title,
            codeLanguage: codeLanguage);

    /// <summary>Creates a new link proof submission.</summary>
    public static ProofSubmission CreateLinkProof(
        Guid taskId,
        Guid requirementId,
        Guid submittedByMemberId,
        string externalUrl,
        string? notes = null,
        string? title = null,
        RequirementKind requirementKind = RequirementKind.Link)
        => new(
            Guid.NewGuid(),
            taskId,
            requirementId,
            submittedByMemberId,
            requirementKind,
            textContent: notes,
            externalUrl: externalUrl,
            artifactType: ProofArtifactType.Link,
            title: title);

    /// <summary>Creates a new text note proof submission.</summary>
    public static ProofSubmission CreateTextProof(
        Guid taskId,
        Guid requirementId,
        Guid submittedByMemberId,
        string textContent,
        string? title = null)
        => new(
            Guid.NewGuid(),
            taskId,
            requirementId,
            submittedByMemberId,
            RequirementKind.TextNote,
            textContent: textContent,
            artifactType: ProofArtifactType.TextNote,
            title: title);

    /// <summary>Creates an inline code snippet proof submission with optional prior revision snapshot.</summary>
    public static ProofSubmission CreateCodeSnippetProof(
        Guid taskId,
        Guid requirementId,
        Guid submittedByMemberId,
        string title,
        string codeLanguage,
        string codeContent,
        string? previousCodeContent = null,
        RequirementKind requirementKind = RequirementKind.File)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException("Code snippet title is required.");
        }

        return new(
            Guid.NewGuid(),
            taskId,
            requirementId,
            submittedByMemberId,
            requirementKind,
            textContent: codeContent,
            artifactType: ProofArtifactType.CodeSnippet,
            title: title,
            codeLanguage: codeLanguage,
            previousTextContent: previousCodeContent);
    }

    /// <summary>Creates an approval request or direct reviewer sign-off submission.</summary>
    public static ProofSubmission CreateApprovalProof(
        Guid taskId,
        Guid requirementId,
        Guid memberId,
        string? notes,
        bool autoVerify = false)
    {
        var submission = new ProofSubmission(
            Guid.NewGuid(),
            taskId,
            requirementId,
            memberId,
            RequirementKind.Approval,
            textContent: string.IsNullOrWhiteSpace(notes) ? "Approval sign-off recorded." : notes,
            artifactType: ProofArtifactType.Approval);

        if (autoVerify)
        {
            submission.Verify(memberId, notes ?? "Signed off by reviewer.");
        }

        return submission;
    }

    /// <summary>
    /// Updates an existing proof submission (title, notes, URL, code snippet, or replacement file),
    /// preserving the prior text/code snapshot for diffs and resetting verification to Pending if previously reviewed.
    /// </summary>
    public void UpdateProof(
        string? title = null,
        string? textContent = null,
        string? externalUrl = null,
        string? codeLanguage = null,
        string? originalFileName = null,
        string? storedFilePath = null,
        string? contentType = null,
        long? fileSizeBytes = null,
        string? previousTextSnapshot = null)
    {
        var nextTitle = title is null ? Title : (string.IsNullOrWhiteSpace(title) ? null : title.Trim());
        var nextLanguage = codeLanguage is null ? CodeLanguage : codeLanguage.Trim().TrimStart('.').ToLowerInvariant();
        var nextUrl = externalUrl is null ? ExternalUrl : externalUrl.Trim();
        var nextFileName = originalFileName ?? OriginalFileName;
        var nextStoredPath = storedFilePath ?? StoredFilePath;
        var nextContentType = contentType ?? ContentType;
        var nextFileSize = fileSizeBytes ?? FileSizeBytes;

        var nextText = textContent is null
            ? TextContent
            : (ArtifactType == ProofArtifactType.CodeSnippet ? textContent : textContent.Trim());

        ValidatePayloadForArtifact(ArtifactType, nextText, nextUrl, nextFileName, nextStoredPath, nextFileSize);

        // Capture prior code/text snapshot whenever the content meaningfully changes.
        if (!string.IsNullOrEmpty(previousTextSnapshot))
        {
            PreviousTextContent = previousTextSnapshot;
        }
        else if (ArtifactType == ProofArtifactType.CodeSnippet &&
                 TextContent is not null &&
                 nextText is not null &&
                 !string.Equals(TextContent, nextText, StringComparison.Ordinal))
        {
            PreviousTextContent = TextContent;
        }

        Title = nextTitle;
        CodeLanguage = nextLanguage;
        TextContent = nextText;
        ExternalUrl = nextUrl;
        OriginalFileName = nextFileName;
        StoredFilePath = nextStoredPath;
        ContentType = nextContentType;
        FileSizeBytes = nextFileSize;
        UpdatedAtUtc = DateTime.UtcNow;

        // Any edit after verification or rejection requires fresh review.
        if (VerificationStatus is ProofVerificationStatus.Verified or ProofVerificationStatus.Rejected)
        {
            VerificationStatus = ProofVerificationStatus.Pending;
            VerifiedByMemberId = null;
            VerificationNotes = null;
            VerifiedAtUtc = null;
        }
    }

    /// <summary>Captures a prior revision snapshot (e.g., from an earlier file or snippet on the same requirement).</summary>
    public void SetPreviousTextSnapshot(string? previousContent)
    {
        if (!string.IsNullOrEmpty(previousContent))
        {
            PreviousTextContent = previousContent;
        }
    }

    /// <summary>Marks this submission as verified by the specified reviewer.</summary>
    public void Verify(Guid reviewerMemberId, string? notes = null)
    {
        if (reviewerMemberId == Guid.Empty)
        {
            throw new DomainValidationException("A valid reviewer member ID is required to verify proof.");
        }

        VerificationStatus = ProofVerificationStatus.Verified;
        VerifiedByMemberId = reviewerMemberId;
        VerificationNotes = string.IsNullOrWhiteSpace(notes) ? "Verified." : notes.Trim();
        VerifiedAtUtc = DateTime.UtcNow;
    }

    /// <summary>Marks this submission as rejected with mandatory feedback explaining what must be fixed.</summary>
    public void Reject(Guid reviewerMemberId, string reason)
    {
        if (reviewerMemberId == Guid.Empty)
        {
            throw new DomainValidationException("A valid reviewer member ID is required to reject proof.");
        }

        var cleanReason = (reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanReason))
        {
            throw new DomainValidationException("A rejection reason is required when rejecting proof.");
        }

        VerificationStatus = ProofVerificationStatus.Rejected;
        VerifiedByMemberId = reviewerMemberId;
        VerificationNotes = cleanReason;
        VerifiedAtUtc = DateTime.UtcNow;
    }

    private static ProofArtifactType MapDefaultArtifactType(RequirementKind kind) => kind switch
    {
        RequirementKind.File => ProofArtifactType.File,
        RequirementKind.Link => ProofArtifactType.Link,
        RequirementKind.TextNote => ProofArtifactType.TextNote,
        RequirementKind.Approval => ProofArtifactType.Approval,
        _ => ProofArtifactType.File
    };

    private static void ValidatePayloadForArtifact(
        ProofArtifactType artifactType,
        string? textContent,
        string? externalUrl,
        string? originalFileName,
        string? storedFilePath,
        long? fileSizeBytes)
    {
        switch (artifactType)
        {
            case ProofArtifactType.File:
                if (string.IsNullOrWhiteSpace(originalFileName) || string.IsNullOrWhiteSpace(storedFilePath))
                {
                    throw new DomainValidationException("File proof requires both original file name and stored path.");
                }
                if (fileSizeBytes is null or <= 0)
                {
                    throw new DomainValidationException("Uploaded file cannot be empty (0 bytes).");
                }
                break;

            case ProofArtifactType.Link:
                if (string.IsNullOrWhiteSpace(externalUrl) ||
                    !Uri.TryCreate(externalUrl.Trim(), UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    throw new DomainValidationException("Link proof requires a valid absolute HTTP or HTTPS URL.");
                }
                break;

            case ProofArtifactType.CodeSnippet:
                if (string.IsNullOrWhiteSpace(textContent))
                {
                    throw new DomainValidationException("Code snippet content cannot be empty.");
                }
                break;

            case ProofArtifactType.TextNote:
                if (string.IsNullOrWhiteSpace(textContent))
                {
                    throw new DomainValidationException("Text note proof cannot be empty.");
                }
                break;

            case ProofArtifactType.Approval:
                break;

            default:
                throw new DomainValidationException($"Unsupported proof artifact type '{artifactType}'.");
        }
    }
}
