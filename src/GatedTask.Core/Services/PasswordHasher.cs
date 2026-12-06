using System.Security.Cryptography;
using System.Text;
using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Services;

/// <summary>
/// PBKDF2-SHA256 password hashing and constant-time verification helper using standard .NET cryptography.
/// </summary>
public static class PasswordHasher
{
    private const int Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    /// <summary>Hashes a plaintext password with a random 128-bit salt.</summary>
    public static string Hash(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            throw new DomainValidationException("Password must be at least 8 characters long.");
        }

        if (!password.Any(character => char.IsPunctuation(character) || char.IsSymbol(character)))
        {
            throw new DomainValidationException("Password must contain at least one special character.");
        }

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var derived = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            HashBytes);

        return $"pbkdf2-sha256${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";
    }

    /// <summary>Verifies <paramref name="password"/> against a stored <paramref name="encodedHash"/>.</summary>
    public static bool Verify(string password, string encodedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(encodedHash))
        {
            return false;
        }

        var parts = encodedHash.Split('$');
        if (parts.Length != 3 || parts[0] != "pbkdf2-sha256")
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                Iterations,
                HashAlgorithmName.SHA256,
                expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
