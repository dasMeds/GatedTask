using System.Text.RegularExpressions;

namespace GatedTask.Core.Services;

/// <summary>Validates the minimum password complexity required by GatedTask.</summary>
public static class PasswordPolicy
{
    /// <summary>User-facing validation message for invalid passwords.</summary>
    public const string ErrorMessage = "Password must be at least 8 characters and contain a special character.";

    private static readonly Regex SpecialCharacter = new(@"[\p{P}\p{S}]", RegexOptions.Compiled);

    /// <summary>Returns whether the password has at least eight characters and a special character.</summary>
    public static bool IsValid(string? password)
        => password is { Length: >= 8 } && SpecialCharacter.IsMatch(password);
}
