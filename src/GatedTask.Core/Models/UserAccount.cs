using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents an authenticated GatedTask user account persisted in SQLite.
/// </summary>
public sealed class UserAccount
{
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Lead",
        "Reviewer",
        "Developer",
        "Contributor"
    };

    /// <summary>Unique identifier of the registered user.</summary>
    public Guid Id { get; private set; }

    /// <summary>Display name shown on tasks, proofs, comments, and timeline events.</summary>
    public string FullName { get; private set; }

    /// <summary>Normalized lowercase login email address.</summary>
    public string Email { get; private set; }

    /// <summary>Salted PBKDF2-SHA256 password hash string.</summary>
    public string PasswordHash { get; private set; }

    /// <summary>Default workspace role assigned when auto-enrolling in a Space.</summary>
    public string DefaultRole { get; private set; }

    /// <summary>Two-letter avatar initials derived from <see cref="FullName"/>.</summary>
    public string AvatarInitials { get; private set; }

    /// <summary>UTC timestamp when the account was registered.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// Initializes a validated <see cref="UserAccount"/> instance.
    /// </summary>
    public UserAccount(
        Guid id,
        string fullName,
        string email,
        string passwordHash,
        string defaultRole = "Contributor",
        DateTime? createdAtUtc = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("User ID cannot be empty.");

        var cleanName = (fullName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanName) || cleanName.Length > 100)
        {
            throw new DomainValidationException("Full name is required and must be at most 100 characters.");
        }

        var cleanEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(cleanEmail) || !cleanEmail.Contains('@') || !cleanEmail.Contains('.'))
        {
            throw new DomainValidationException("A valid email address is required.");
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new DomainValidationException("Password hash is required.");
        }

        var candidateRole = string.IsNullOrWhiteSpace(defaultRole) ? "Contributor" : defaultRole.Trim();
        var normalizedRole = AllowedRoles.FirstOrDefault(r => string.Equals(r, candidateRole, StringComparison.OrdinalIgnoreCase))
            ?? throw new DomainValidationException("Role must be Lead, Reviewer, Developer, or Contributor.");

        Id = id;
        FullName = cleanName;
        Email = cleanEmail;
        PasswordHash = passwordHash;
        DefaultRole = normalizedRole;
        AvatarInitials = ComputeInitials(cleanName);
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>Factory method creating a new registered user account.</summary>
    public static UserAccount Register(string fullName, string email, string passwordHash, string defaultRole = "Contributor")
        => new(Guid.NewGuid(), fullName, email, passwordHash, defaultRole, DateTime.UtcNow);

    /// <summary>Replaces the stored password hash after verifying the current password.</summary>
    public void ChangePassword(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new DomainValidationException("Password hash is required.");
        }

        PasswordHash = passwordHash;
    }

    /// <summary>Updates the user's display name and its derived avatar initials.</summary>
    public void UpdateProfileDetails(string fullName)
    {
        var cleanName = (fullName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanName) || cleanName.Length > 100)
        {
            throw new DomainValidationException("Full name is required and must be at most 100 characters.");
        }

        FullName = cleanName;
        AvatarInitials = ComputeInitials(cleanName);
    }

    private static string ComputeInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "GT",
            1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
            _ => $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}"
        };
    }
}
