using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents a collaborative student or engineering project group that owns tasks and members.
/// Enforces domain invariants via private setters and validated construction/mutation methods.
/// </summary>
public sealed class ProjectGroup
{
    private readonly List<GroupMember> _members = new();

    /// <summary>Unique identifier for the project group.</summary>
    public Guid Id { get; private set; }

    /// <summary>Display name of the project group (e.g., "CS-401 Capstone Team Alpha").</summary>
    public string Name { get; private set; }

    /// <summary>Course, cohort, or organization code (e.g., "CS-401").</summary>
    public string CourseCode { get; private set; }

    /// <summary>Concise summary of the group's project scope.</summary>
    public string Description { get; private set; }

    /// <summary>GitHub-style URL slug (e.g., "team-alpha/gated-task").</summary>
    public string RepositorySlug { get; private set; }

    /// <summary>Optional Teams-style background value (<c>"preset:key"</c>, <c>"file:storedPath"</c>, or null).</summary>
    public string? BackgroundPhoto { get; private set; }

    /// <summary>UTC timestamp when the group was created.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Read-only snapshot of members belonging to this group.</summary>
    public IReadOnlyCollection<GroupMember> Members => _members.AsReadOnly();

    /// <summary>
    /// Initializes a validated <see cref="ProjectGroup"/> domain instance.
    /// </summary>
    public ProjectGroup(
        Guid id,
        string name,
        string courseCode,
        string description,
        string? repositorySlug = null,
        DateTime? createdAtUtc = null,
        string? backgroundPhoto = null)
    {
        if (id == Guid.Empty)
        {
            throw new DomainValidationException("Group ID cannot be empty.");
        }

        Id = id;
        Name = ValidateRequiredText(name, nameof(name), 120);
        CourseCode = ValidateRequiredText(courseCode, nameof(courseCode), 40);
        Description = (description ?? string.Empty).Trim();
        RepositorySlug = NormalizeSlug(string.IsNullOrWhiteSpace(repositorySlug) ? $"{courseCode}-{name}" : repositorySlug);
        BackgroundPhoto = string.IsNullOrWhiteSpace(backgroundPhoto) ? null : backgroundPhoto.Trim();
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Factory method for creating a new project group with a generated identifier.
    /// </summary>
    public static ProjectGroup Create(string name, string courseCode, string description, string? repositorySlug = null)
        => new(Guid.NewGuid(), name, courseCode, description, repositorySlug, DateTime.UtcNow);

    /// <summary>
    /// Updates editable metadata of the group while preserving identity and creation timestamp.
    /// </summary>
    public void UpdateDetails(string name, string courseCode, string description, string? repositorySlug = null)
    {
        Name = ValidateRequiredText(name, nameof(name), 120);
        CourseCode = ValidateRequiredText(courseCode, nameof(courseCode), 40);
        Description = (description ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(repositorySlug))
        {
            RepositorySlug = NormalizeSlug(repositorySlug);
        }
    }

    /// <summary>Updates the Space's Teams-style background preset or uploaded photo key (null resets).</summary>
    public void UpdateBackgroundPhoto(string? backgroundPhoto)
    {
        BackgroundPhoto = string.IsNullOrWhiteSpace(backgroundPhoto) ? null : backgroundPhoto.Trim();
    }

    /// <summary>
    /// Registers a member in the in-memory group roster if not already present.
    /// </summary>
    public void AttachMember(GroupMember member)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (member.GroupId != Id)
        {
            throw new DomainValidationException("Member belongs to a different group.");
        }

        if (_members.All(m => m.Id != member.Id))
        {
            _members.Add(member);
        }
    }

    private static string ValidateRequiredText(string value, string paramName, int maxLength)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new DomainValidationException($"Field '{paramName}' is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException($"Field '{paramName}' cannot exceed {maxLength} characters.");
        }

        return trimmed;
    }

    private static string NormalizeSlug(string raw)
    {
        var chars = raw.Trim().ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) || ch == '/' ? ch : '-')
            .ToArray();
        var collapsed = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(collapsed) ? "project-group" : collapsed;
    }
}
