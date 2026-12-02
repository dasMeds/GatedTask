using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Immutable evaluation outcome produced by a polymorphic <see cref="TaskRequirement"/>.
/// </summary>
public sealed record RequirementEvaluationResult(
    Guid RequirementId,
    string Title,
    RequirementKind Kind,
    bool IsMandatory,
    bool IsSatisfied,
    string Summary,
    string? BlockerReason);

/// <summary>
/// Abstract base class representing a completion requirement attached to a <see cref="GroupTask"/>.
/// Demonstrates OOP inheritance and polymorphism: concrete subclasses encapsulate type-specific
/// validation rules and override <see cref="EvaluateCompletion"/>.
/// </summary>
public abstract class TaskRequirement
{
    /// <summary>Unique identifier of the requirement item.</summary>
    public Guid Id { get; private set; }

    /// <summary>Foreign key referencing the owning <see cref="GroupTask"/>.</summary>
    public Guid TaskId { get; private set; }

    /// <summary>Short checklist heading (e.g., "Attach Signed Lab Report PDF").</summary>
    public string Title { get; private set; }

    /// <summary>Detailed acceptance criteria shown to group members.</summary>
    public string Description { get; private set; }

    /// <summary>Whether satisfying this requirement is mandatory before task completion.</summary>
    public bool IsMandatory { get; private set; }

    /// <summary>Display ordering index within the task checklist.</summary>
    public int OrderIndex { get; private set; }

    /// <summary>UTC timestamp when this requirement was created.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Polymorphic discriminator specifying the concrete requirement category.</summary>
    public abstract RequirementKind Kind { get; }

    /// <summary>Human-readable rule summary persisted and surfaced in the UI.</summary>
    public abstract string RuleDescription { get; }

    /// <summary>
    /// Protected base constructor enforcing common requirement invariants.
    /// </summary>
    protected TaskRequirement(
        Guid id,
        Guid taskId,
        string title,
        string description,
        bool isMandatory,
        int orderIndex,
        DateTime? createdAtUtc = null)
    {
        if (id == Guid.Empty)
        {
            throw new DomainValidationException("Requirement ID cannot be empty.");
        }

        if (taskId == Guid.Empty)
        {
            throw new DomainValidationException("Task ID is required for a requirement.");
        }

        var cleanTitle = (title ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanTitle))
        {
            throw new DomainValidationException("Requirement title is required.");
        }

        if (cleanTitle.Length > 160)
        {
            throw new DomainValidationException("Requirement title cannot exceed 160 characters.");
        }

        Id = id;
        TaskId = taskId;
        Title = cleanTitle;
        Description = (description ?? string.Empty).Trim();
        IsMandatory = isMandatory;
        OrderIndex = Math.Max(0, orderIndex);
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Evaluates whether the supplied <paramref name="submissions"/> satisfy this requirement's contract.
    /// </summary>
    public abstract RequirementEvaluationResult EvaluateCompletion(
        IEnumerable<ProofSubmission> submissions,
        IReadOnlyDictionary<Guid, GroupMember>? membersById = null);

    /// <summary>
    /// Shared helper returning non-rejected proof submissions targeting this requirement, ordered newest first.
    /// </summary>
    protected IReadOnlyList<ProofSubmission> GetActiveSubmissions(IEnumerable<ProofSubmission> submissions)
    {
        ArgumentNullException.ThrowIfNull(submissions);
        return submissions
            .Where(s => s.RequirementId == Id && s.VerificationStatus != ProofVerificationStatus.Rejected)
            .OrderByDescending(s => s.SubmittedAtUtc)
            .ToList();
    }

    /// <summary>
    /// Shared helper checking if any submission targeting this requirement was explicitly rejected without a newer replacement.
    /// </summary>
    protected ProofSubmission? GetLatestRejectedSubmission(IEnumerable<ProofSubmission> submissions)
    {
        return submissions
            .Where(s => s.RequirementId == Id && s.VerificationStatus == ProofVerificationStatus.Rejected)
            .OrderByDescending(s => s.VerifiedAtUtc ?? s.SubmittedAtUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// Polymorphic factory instantiating the concrete <see cref="TaskRequirement"/> subclass for a given <see cref="RequirementKind"/>.
    /// </summary>
    public static TaskRequirement Create(
        RequirementKind kind,
        Guid taskId,
        string title,
        string description,
        bool isMandatory = true,
        int orderIndex = 0,
        string? allowedExtensions = null,
        long? maxFileSizeBytes = null,
        string? requiredHostPrefix = null,
        int? minimumCharacterCount = null,
        int? requiredApprovals = null,
        string? requiredReviewerRole = null,
        bool requireReviewerVerification = false,
        Guid? existingId = null,
        DateTime? createdAtUtc = null)
    {
        var id = existingId ?? Guid.NewGuid();
        return kind switch
        {
            RequirementKind.File => new FileUploadRequirement(
                id,
                taskId,
                title,
                description,
                isMandatory,
                orderIndex,
                allowedExtensions,
                maxFileSizeBytes ?? FileUploadRequirement.DefaultMaxFileSizeBytes,
                requireReviewerVerification,
                createdAtUtc),

            RequirementKind.Link => new LinkProofRequirement(
                id,
                taskId,
                title,
                description,
                isMandatory,
                orderIndex,
                requiredHostPrefix,
                requireReviewerVerification,
                createdAtUtc),

            RequirementKind.TextNote => new TextNoteRequirement(
                id,
                taskId,
                title,
                description,
                isMandatory,
                orderIndex,
                minimumCharacterCount ?? TextNoteRequirement.DefaultMinimumCharacters,
                requireReviewerVerification,
                createdAtUtc),

            RequirementKind.Approval => new ReviewerSignOffRequirement(
                id,
                taskId,
                title,
                description,
                isMandatory,
                orderIndex,
                requiredApprovals ?? 1,
                requiredReviewerRole,
                createdAtUtc),

            _ => throw new DomainValidationException($"Unsupported requirement kind '{kind}'.")
        };
    }
}

/// <summary>
/// Concrete requirement requiring at least one valid uploaded file matching extension and size constraints.
/// </summary>
public sealed class FileUploadRequirement : TaskRequirement
{
    /// <summary>Default maximum allowed upload size (10 MB).</summary>
    public const long DefaultMaxFileSizeBytes = 10 * 1024 * 1024;

    /// <summary>Default allowed extension list supporting code files, directory ZIPs, documents, and images.</summary>
    public const string DefaultAllowedExtensionsCsv = Services.CodeLanguageDetector.DefaultSupportedUploadExtensionsCsv;

    /// <summary>Comma-separated allowed file extensions (e.g., ".pdf,.zip,.png"), or empty for any extension.</summary>
    public string AllowedExtensionsCsv { get; private set; }

    /// <summary>Maximum allowed file size in bytes.</summary>
    public long MaxFileSizeBytes { get; private set; }

    /// <summary>Whether a reviewer must also verify the uploaded file before completion.</summary>
    public bool RequireReviewerVerification { get; private set; }

    /// <inheritdoc />
    public override RequirementKind Kind => RequirementKind.File;

    /// <inheritdoc />
    public override string RuleDescription =>
        $"{FormatExtensionSummary()} · <= {MaxFileSizeBytes / (1024 * 1024)} MB" +
        (RequireReviewerVerification ? " + reviewer verification" : "");

    private static readonly HashSet<string> DocExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".docx", ".txt", ".md" };
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".gif" };
    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase) { ".zip" };

    private string FormatExtensionSummary()
    {
        if (AllowedExtensions.Count == 0)
        {
            return "Files, docs, code & ZIP";
        }

        if (AllowedExtensions.Count <= 3)
        {
            return string.Join(", ", AllowedExtensions);
        }

        var hasDocs = AllowedExtensions.Any(DocExtensions.Contains);
        var hasImages = AllowedExtensions.Any(ImageExtensions.Contains);
        var hasZip = AllowedExtensions.Any(ArchiveExtensions.Contains);
        var hasCode = AllowedExtensions.Any(ext =>
            !DocExtensions.Contains(ext) && !ImageExtensions.Contains(ext) && !ArchiveExtensions.Contains(ext));

        if (hasDocs && hasCode && hasZip && hasImages)
        {
            return "Files, docs, code & ZIP";
        }

        var categories = new List<string>();
        if (hasDocs) categories.Add("Docs");
        if (hasCode) categories.Add("Code");
        if (hasZip) categories.Add("ZIP");
        if (hasImages) categories.Add("Images");

        return categories.Count > 1
            ? $"{string.Join(", ", categories.Take(categories.Count - 1))} & {categories[^1]}"
            : categories.FirstOrDefault() ?? "Allowed files";
    }

    /// <summary>Parsed normalized list of allowed file extensions.</summary>
    public IReadOnlyList<string> AllowedExtensions { get; }

    /// <summary>
    /// Initializes a validated <see cref="FileUploadRequirement"/>.
    /// </summary>
    public FileUploadRequirement(
        Guid id,
        Guid taskId,
        string title,
        string description,
        bool isMandatory,
        int orderIndex,
        string? allowedExtensionsCsv = null,
        long maxFileSizeBytes = DefaultMaxFileSizeBytes,
        bool requireReviewerVerification = false,
        DateTime? createdAtUtc = null)
        : base(id, taskId, title, description, isMandatory, orderIndex, createdAtUtc)
    {
        if (maxFileSizeBytes <= 0)
        {
            throw new DomainValidationException("Max file size must be greater than zero bytes.");
        }

        AllowedExtensions = ParseExtensions(allowedExtensionsCsv);
        AllowedExtensionsCsv = string.Join(",", AllowedExtensions);
        MaxFileSizeBytes = maxFileSizeBytes;
        RequireReviewerVerification = requireReviewerVerification;
    }

    /// <inheritdoc />
    public override RequirementEvaluationResult EvaluateCompletion(
        IEnumerable<ProofSubmission> submissions,
        IReadOnlyDictionary<Guid, GroupMember>? membersById = null)
    {
        var active = GetActiveSubmissions(submissions)
            .Where(s => s.ArtifactType is ProofArtifactType.File or ProofArtifactType.Link or ProofArtifactType.CodeSnippet)
            .ToList();

        if (active.Count == 0)
        {
            var rejected = GetLatestRejectedSubmission(submissions);
            var reason = rejected is not null
                ? $"Last proof '{rejected.Title ?? rejected.OriginalFileName ?? rejected.ExternalUrl ?? "submission"}' was rejected: {rejected.VerificationNotes ?? "Needs revision"}."
                : "No file, link, or code proof has been attached yet.";
            return new RequirementEvaluationResult(Id, Title, Kind, IsMandatory, false, "Awaiting proof artifact", reason);
        }

        foreach (var item in active)
        {
            if (item.ArtifactType == ProofArtifactType.File)
            {
                if (string.IsNullOrWhiteSpace(item.StoredFilePath) || string.IsNullOrWhiteSpace(item.OriginalFileName))
                {
                    continue;
                }

                if (item.FileSizeBytes is null or <= 0 || item.FileSizeBytes > MaxFileSizeBytes)
                {
                    continue;
                }

                var ext = Path.GetExtension(item.OriginalFileName).ToLowerInvariant();
                if (AllowedExtensions.Count > 0 && !AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (RequireReviewerVerification && item.VerificationStatus != ProofVerificationStatus.Verified)
                {
                    return new RequirementEvaluationResult(
                        Id, Title, Kind, IsMandatory, false,
                        $"Uploaded '{item.OriginalFileName}' (pending verification)",
                        $"File '{item.OriginalFileName}' is uploaded but requires reviewer verification.");
                }

                return new RequirementEvaluationResult(
                    Id, Title, Kind, IsMandatory, true,
                    $"Satisfied by '{item.OriginalFileName}'",
                    null);
            }

            if (item.ArtifactType == ProofArtifactType.Link &&
                !string.IsNullOrWhiteSpace(item.ExternalUrl) &&
                Uri.TryCreate(item.ExternalUrl, UriKind.Absolute, out var parsed) &&
                (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
            {
                if (RequireReviewerVerification && item.VerificationStatus != ProofVerificationStatus.Verified)
                {
                    return new RequirementEvaluationResult(
                        Id, Title, Kind, IsMandatory, false,
                        $"Linked '{item.Title ?? item.ExternalUrl}' (pending verification)",
                        $"Link '{item.Title ?? item.ExternalUrl}' requires reviewer verification.");
                }

                return new RequirementEvaluationResult(
                    Id, Title, Kind, IsMandatory, true,
                    $"Satisfied by link '{item.Title ?? item.ExternalUrl}'",
                    null);
            }

            if (item.ArtifactType == ProofArtifactType.CodeSnippet &&
                !string.IsNullOrWhiteSpace(item.TextContent))
            {
                if (RequireReviewerVerification && item.VerificationStatus != ProofVerificationStatus.Verified)
                {
                    return new RequirementEvaluationResult(
                        Id, Title, Kind, IsMandatory, false,
                        $"Snippet '{item.Title ?? "Code"}' (pending verification)",
                        $"Code snippet '{item.Title ?? "Code"}' requires reviewer verification.");
                }

                return new RequirementEvaluationResult(
                    Id, Title, Kind, IsMandatory, true,
                    $"Satisfied by code snippet '{item.Title ?? "Code"}'",
                    null);
            }
        }

        var allowedLabel = AllowedExtensions.Count > 0 ? string.Join(", ", AllowedExtensions) : "any format";
        return new RequirementEvaluationResult(
            Id,
            Title,
            Kind,
            IsMandatory,
            false,
            "Uploaded file does not satisfy constraints",
            $"Requires a valid non-empty file ({allowedLabel}) up to {MaxFileSizeBytes / (1024 * 1024)} MB.");
    }

    private static IReadOnlyList<string> ParseExtensions(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return Array.Empty<string>();
        }

        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(ext => ext.Trim().ToLowerInvariant())
            .Where(ext => ext.Length > 0)
            .Select(ext => ext.StartsWith('.') ? ext : "." + ext)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}

/// <summary>
/// Concrete requirement requiring a valid absolute HTTP/HTTPS URI (optionally matching a host/prefix).
/// </summary>
public sealed class LinkProofRequirement : TaskRequirement
{
    /// <summary>Optional URL or host prefix (e.g., "github.com" or "https://docs.google.com").</summary>
    public string RequiredHostPrefix { get; private set; }

    /// <summary>Whether a reviewer must verify the submitted link.</summary>
    public bool RequireReviewerVerification { get; private set; }

    /// <inheritdoc />
    public override RequirementKind Kind => RequirementKind.Link;

    /// <inheritdoc />
    public override string RuleDescription =>
        $"Valid HTTPS/HTTP link{(string.IsNullOrEmpty(RequiredHostPrefix) ? "" : $" matching '{RequiredHostPrefix}'")}" +
        (RequireReviewerVerification ? " + reviewer verification" : "");

    /// <summary>
    /// Initializes a validated <see cref="LinkProofRequirement"/>.
    /// </summary>
    public LinkProofRequirement(
        Guid id,
        Guid taskId,
        string title,
        string description,
        bool isMandatory,
        int orderIndex,
        string? requiredHostPrefix = null,
        bool requireReviewerVerification = false,
        DateTime? createdAtUtc = null)
        : base(id, taskId, title, description, isMandatory, orderIndex, createdAtUtc)
    {
        RequiredHostPrefix = (requiredHostPrefix ?? string.Empty).Trim();
        RequireReviewerVerification = requireReviewerVerification;
    }

    /// <inheritdoc />
    public override RequirementEvaluationResult EvaluateCompletion(
        IEnumerable<ProofSubmission> submissions,
        IReadOnlyDictionary<Guid, GroupMember>? membersById = null)
    {
        var active = GetActiveSubmissions(submissions)
            .Where(s => s.ArtifactType == ProofArtifactType.Link)
            .ToList();

        if (active.Count == 0)
        {
            var rejected = GetLatestRejectedSubmission(submissions);
            var reason = rejected is not null
                ? $"Submitted link '{rejected.ExternalUrl}' was rejected: {rejected.VerificationNotes ?? "Invalid link"}."
                : "No reference link has been submitted yet.";
            return new RequirementEvaluationResult(Id, Title, Kind, IsMandatory, false, "Awaiting link proof", reason);
        }

        foreach (var link in active)
        {
            if (string.IsNullOrWhiteSpace(link.ExternalUrl) ||
                !Uri.TryCreate(link.ExternalUrl, UriKind.Absolute, out var parsed) ||
                (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(RequiredHostPrefix) &&
                !link.ExternalUrl.Contains(RequiredHostPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (RequireReviewerVerification && link.VerificationStatus != ProofVerificationStatus.Verified)
            {
                return new RequirementEvaluationResult(
                    Id,
                    Title,
                    Kind,
                    IsMandatory,
                    false,
                    $"Submitted link '{link.ExternalUrl}' (pending verification)",
                    $"Link '{link.ExternalUrl}' requires reviewer verification.");
            }

            return new RequirementEvaluationResult(
                Id,
                Title,
                Kind,
                IsMandatory,
                true,
                $"Satisfied by {link.ExternalUrl}",
                null);
        }

        return new RequirementEvaluationResult(
            Id,
            Title,
            Kind,
            IsMandatory,
            false,
            "Link does not match required constraints",
            string.IsNullOrEmpty(RequiredHostPrefix)
                ? "Requires a valid HTTP or HTTPS URL."
                : $"Requires a valid URL containing '{RequiredHostPrefix}'.");
    }
}

/// <summary>
/// Concrete requirement requiring a substantive written summary or evidence note of minimum length.
/// </summary>
public sealed class TextNoteRequirement : TaskRequirement
{
    /// <summary>Default minimum character threshold for text proof notes.</summary>
    public const int DefaultMinimumCharacters = 20;

    /// <summary>Minimum trimmed character length required for the note.</summary>
    public int MinimumCharacterCount { get; private set; }

    /// <summary>Whether a reviewer must verify the written note.</summary>
    public bool RequireReviewerVerification { get; private set; }

    /// <inheritdoc />
    public override RequirementKind Kind => RequirementKind.TextNote;

    /// <inheritdoc />
    public override string RuleDescription =>
        $"Written proof note (>= {MinimumCharacterCount} chars)" +
        (RequireReviewerVerification ? " + reviewer verification" : "");

    /// <summary>
    /// Initializes a validated <see cref="TextNoteRequirement"/>.
    /// </summary>
    public TextNoteRequirement(
        Guid id,
        Guid taskId,
        string title,
        string description,
        bool isMandatory,
        int orderIndex,
        int minimumCharacterCount = DefaultMinimumCharacters,
        bool requireReviewerVerification = false,
        DateTime? createdAtUtc = null)
        : base(id, taskId, title, description, isMandatory, orderIndex, createdAtUtc)
    {
        if (minimumCharacterCount < 1)
        {
            throw new DomainValidationException("Minimum character count must be at least 1.");
        }

        MinimumCharacterCount = minimumCharacterCount;
        RequireReviewerVerification = requireReviewerVerification;
    }

    /// <inheritdoc />
    public override RequirementEvaluationResult EvaluateCompletion(
        IEnumerable<ProofSubmission> submissions,
        IReadOnlyDictionary<Guid, GroupMember>? membersById = null)
    {
        var active = GetActiveSubmissions(submissions)
            .Where(s => s.ArtifactType is ProofArtifactType.TextNote or ProofArtifactType.CodeSnippet)
            .ToList();

        if (active.Count == 0)
        {
            var rejected = GetLatestRejectedSubmission(submissions);
            var reason = rejected is not null
                ? $"Submitted note was rejected: {rejected.VerificationNotes ?? "Insufficient detail"}."
                : $"Requires a written note of at least {MinimumCharacterCount} characters.";
            return new RequirementEvaluationResult(Id, Title, Kind, IsMandatory, false, "Awaiting text note", reason);
        }

        foreach (var note in active)
        {
            var trimmedLength = (note.TextContent ?? string.Empty).Trim().Length;
            if (trimmedLength < MinimumCharacterCount)
            {
                continue;
            }

            if (RequireReviewerVerification && note.VerificationStatus != ProofVerificationStatus.Verified)
            {
                return new RequirementEvaluationResult(
                    Id,
                    Title,
                    Kind,
                    IsMandatory,
                    false,
                    $"Note submitted ({trimmedLength} chars, pending verification)",
                    "Text note meets length threshold but awaits reviewer verification.");
            }

            return new RequirementEvaluationResult(
                Id,
                Title,
                Kind,
                IsMandatory,
                true,
                $"Satisfied ({trimmedLength} characters documented)",
                null);
        }

        return new RequirementEvaluationResult(
            Id,
            Title,
            Kind,
            IsMandatory,
            false,
            "Text note too short",
            $"Submitted note must contain at least {MinimumCharacterCount} non-whitespace characters.");
    }
}

/// <summary>
/// Concrete requirement requiring explicit verified sign-off from one or more qualified group reviewers.
/// </summary>
public sealed class ReviewerSignOffRequirement : TaskRequirement
{
    /// <summary>Number of distinct reviewer approvals required.</summary>
    public int RequiredApprovals { get; private set; }

    /// <summary>Optional role constraint (e.g., "Reviewer" or "Lead"). Empty allows any member.</summary>
    public string RequiredReviewerRole { get; private set; }

    /// <inheritdoc />
    public override RequirementKind Kind => RequirementKind.Approval;

    /// <inheritdoc />
    public override string RuleDescription =>
        $"{RequiredApprovals} verified sign-off(s)" +
        (string.IsNullOrEmpty(RequiredReviewerRole) ? "" : $" from '{RequiredReviewerRole}' or Lead");

    /// <summary>
    /// Initializes a validated <see cref="ReviewerSignOffRequirement"/>.
    /// </summary>
    public ReviewerSignOffRequirement(
        Guid id,
        Guid taskId,
        string title,
        string description,
        bool isMandatory,
        int orderIndex,
        int requiredApprovals = 1,
        string? requiredReviewerRole = null,
        DateTime? createdAtUtc = null)
        : base(id, taskId, title, description, isMandatory, orderIndex, createdAtUtc)
    {
        if (requiredApprovals < 1 || requiredApprovals > 10)
        {
            throw new DomainValidationException("Required approvals must be between 1 and 10.");
        }

        RequiredApprovals = requiredApprovals;
        RequiredReviewerRole = (requiredReviewerRole ?? string.Empty).Trim();
    }

    /// <inheritdoc />
    public override RequirementEvaluationResult EvaluateCompletion(
        IEnumerable<ProofSubmission> submissions,
        IReadOnlyDictionary<Guid, GroupMember>? membersById = null)
    {
        var approvalSubmissions = GetActiveSubmissions(submissions)
            .Where(s => s.Kind == RequirementKind.Approval)
            .ToList();

        // Count unique reviewers whose approval submission is explicitly Verified.
        var validApproverIds = new HashSet<Guid>();
        foreach (var submission in approvalSubmissions.Where(s => s.VerificationStatus == ProofVerificationStatus.Verified))
        {
            var reviewerId = submission.VerifiedByMemberId ?? submission.SubmittedByMemberId;
            if (!string.IsNullOrEmpty(RequiredReviewerRole) &&
                membersById is not null &&
                membersById.TryGetValue(reviewerId, out var reviewer) &&
                !reviewer.HasReviewerAuthority(RequiredReviewerRole))
            {
                continue;
            }

            validApproverIds.Add(reviewerId);
        }

        if (validApproverIds.Count >= RequiredApprovals)
        {
            return new RequirementEvaluationResult(
                Id,
                Title,
                Kind,
                IsMandatory,
                true,
                $"Approved ({validApproverIds.Count}/{RequiredApprovals} sign-offs)",
                null);
        }

        var roleHint = string.IsNullOrEmpty(RequiredReviewerRole)
            ? string.Empty
            : $" with role '{RequiredReviewerRole}' (or Lead)";

        var pendingCount = approvalSubmissions.Count(s => s.VerificationStatus == ProofVerificationStatus.Pending);
        var blocker = pendingCount > 0
            ? $"{validApproverIds.Count}/{RequiredApprovals} verified sign-offs ({pendingCount} pending review){roleHint}."
            : $"Requires {RequiredApprovals} verified sign-off(s){roleHint}; currently {validApproverIds.Count}.";

        return new RequirementEvaluationResult(
            Id,
            Title,
            Kind,
            IsMandatory,
            false,
            $"Sign-offs: {validApproverIds.Count}/{RequiredApprovals}",
            blocker);
    }
}
