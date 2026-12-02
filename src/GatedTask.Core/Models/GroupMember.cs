using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents an individual student or collaborator inside a <see cref="ProjectGroup"/>.
/// Tracks identity, role (used by approval gates), and avatar initials.
/// </summary>
public sealed class GroupMember
{
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Lead",
        "Reviewer",
        "Developer",
        "Contributor"
    };

    /// <summary>Unique identifier for the member.</summary>
    public Guid Id { get; private set; }

    /// <summary>Foreign key referencing the owning <see cref="ProjectGroup"/>.</summary>
    public Guid GroupId { get; private set; }

    /// <summary>Full display name of the member.</summary>
    public string FullName { get; private set; }

    /// <summary>Contact or academic email address.</summary>
    public string Email { get; private set; }

    /// <summary>Group role: Lead, Reviewer, Developer, or Contributor.</summary>
    public string Role { get; private set; }

    /// <summary>Two-letter monogram derived from <see cref="FullName"/> for UI badges.</summary>
    public string AvatarInitials { get; private set; }

    /// <summary>UTC timestamp when the member was added to the group.</summary>
    public DateTime JoinedAtUtc { get; private set; }

    /// <summary>
    /// Initializes a validated <see cref="GroupMember"/> domain instance.
    /// </summary>
    public GroupMember(
        Guid id,
        Guid groupId,
        string fullName,
        string email,
        string role,
        DateTime? joinedAtUtc = null)
    {
        if (id == Guid.Empty)
        {
            throw new DomainValidationException("Member ID cannot be empty.");
        }

        if (groupId == Guid.Empty)
        {
            throw new DomainValidationException("Group ID is required for a member.");
        }

        var cleanName = (fullName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            throw new DomainValidationException("Member full name is required.");
        }

        var cleanEmail = (email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanEmail) || !cleanEmail.Contains('@'))
        {
            throw new DomainValidationException("A valid member email address is required.");
        }

        var normalizedRole = NormalizeRole(role);

        Id = id;
        GroupId = groupId;
        FullName = cleanName;
        Email = cleanEmail;
        Role = normalizedRole;
        AvatarInitials = ComputeInitials(cleanName);
        JoinedAtUtc = joinedAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Factory method for creating a new group member with a generated ID.
    /// </summary>
    public static GroupMember Create(Guid groupId, string fullName, string email, string role = "Contributor")
        => new(Guid.NewGuid(), groupId, fullName, email, role, DateTime.UtcNow);

    /// <summary>
    /// Checks whether this member satisfies a required reviewer role (Group Leads always have reviewer authority).
    /// </summary>
    public bool HasReviewerAuthority(string? requiredRole = null)
    {
        if (string.IsNullOrWhiteSpace(requiredRole))
        {
            return true;
        }

        if (string.Equals(Role, "Lead", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(Role, requiredRole.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeRole(string? role)
    {
        var candidate = string.IsNullOrWhiteSpace(role) ? "Contributor" : role.Trim();
        var match = AllowedRoles.FirstOrDefault(r => string.Equals(r, candidate, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            throw new DomainValidationException($"Unsupported member role '{candidate}'. Allowed roles: Lead, Reviewer, Developer, Contributor.");
        }

        return match;
    }

    private static string ComputeInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            return parts[0].Length >= 2
                ? parts[0][..2].ToUpperInvariant()
                : parts[0].ToUpperInvariant();
        }

        return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[^1][0]));
    }
}
