using System.Security.Cryptography;

namespace GatedTask.Core.Models;

/// <summary>
/// Persisted cookie-backed authentication session linking a random token to a <see cref="UserAccount"/>.
/// </summary>
public sealed class AuthSession
{
    /// <summary>Cryptographically random opaque session token.</summary>
    public string Token { get; private set; }

    /// <summary>Authenticated user identifier.</summary>
    public Guid UserId { get; private set; }

    /// <summary>UTC timestamp when the session expires.</summary>
    public DateTime ExpiresAtUtc { get; private set; }

    /// <summary>UTC timestamp when the session was issued.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Initializes an <see cref="AuthSession"/>.</summary>
    public AuthSession(string token, Guid userId, DateTime expiresAtUtc, DateTime? createdAtUtc = null)
    {
        Token = token;
        UserId = userId;
        ExpiresAtUtc = expiresAtUtc.ToUniversalTime();
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>Creates a fresh 7-day authentication session token.</summary>
    public static AuthSession Create(Guid userId, TimeSpan? lifetime = null)
    {
        var raw = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTime.UtcNow;
        return new AuthSession(token, userId, now.Add(lifetime ?? TimeSpan.FromDays(7)), now);
    }
}
