namespace GatedTask.Core.Services;

/// <summary>
/// Result of automatic language and display-title inference for uploaded files and code snippets.
/// </summary>
public sealed record DetectedCodeLanguage(string Key, string DisplayName);

/// <summary>
/// Infers programming/markup/data languages from file extensions and source-code heuristics,
/// and derives clean human-readable display titles when users leave titles blank.
/// </summary>
public static class CodeLanguageDetector
{
    private static readonly Dictionary<string, DetectedCodeLanguage> ExtensionMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = new("cs", "C#"),
        [".js"] = new("js", "JavaScript"),
        [".ts"] = new("ts", "TypeScript"),
        [".jsx"] = new("jsx", "JSX"),
        [".tsx"] = new("tsx", "TSX"),
        [".html"] = new("html", "HTML"),
        [".htm"] = new("html", "HTML"),
        [".css"] = new("css", "CSS"),
        [".py"] = new("py", "Python"),
        [".java"] = new("java", "Java"),
        [".cpp"] = new("cpp", "C++"),
        [".cc"] = new("cpp", "C++"),
        [".cxx"] = new("cpp", "C++"),
        [".c"] = new("c", "C"),
        [".h"] = new("h", "C/C++ Header"),
        [".hpp"] = new("h", "C/C++ Header"),
        [".sql"] = new("sql", "SQL"),
        [".json"] = new("json", "JSON"),
        [".xml"] = new("xml", "XML"),
        [".csproj"] = new("xml", "XML"),
        [".slnx"] = new("xml", "XML"),
        [".yaml"] = new("yaml", "YAML"),
        [".yml"] = new("yaml", "YAML"),
        [".sh"] = new("sh", "Shell"),
        [".bash"] = new("sh", "Shell"),
        [".ps1"] = new("ps1", "PowerShell"),
        [".md"] = new("md", "Markdown"),
        [".txt"] = new("txt", "Plain Text"),
        [".log"] = new("txt", "Log")
    };

    private static readonly Dictionary<string, string> KeyToDisplayMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cs"] = "C#",
        ["js"] = "JavaScript",
        ["ts"] = "TypeScript",
        ["jsx"] = "JSX",
        ["tsx"] = "TSX",
        ["html"] = "HTML",
        ["css"] = "CSS",
        ["py"] = "Python",
        ["java"] = "Java",
        ["cpp"] = "C++",
        ["c"] = "C",
        ["h"] = "C/C++ Header",
        ["sql"] = "SQL",
        ["json"] = "JSON",
        ["xml"] = "XML",
        ["yaml"] = "YAML",
        ["sh"] = "Shell",
        ["ps1"] = "PowerShell",
        ["md"] = "Markdown",
        ["txt"] = "Plain Text"
    };

    private static readonly HashSet<string> DocumentAndImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".rtf", ".xlsx", ".pptx", ".zip", ".png", ".jpg", ".jpeg", ".webp", ".gif"
    };

    /// <summary>Canonical default CSV list of supported file extensions for proof uploads.</summary>
    public const string DefaultSupportedUploadExtensionsCsv =
        ".pdf,.docx,.rtf,.xlsx,.pptx,.zip,.png,.jpg,.jpeg,.webp,.gif,.cs,.js,.ts,.jsx,.tsx,.html,.css,.py,.java,.cpp,.c,.h,.hpp,.sql,.json,.xml,.yaml,.yml,.sh,.ps1,.md,.txt";

    /// <summary>Returns true when <paramref name="extension"/> represents a readable text or code file.</summary>
    public static bool IsCodeOrTextExtension(string? extension)
        => !string.IsNullOrWhiteSpace(extension) && ExtensionMap.ContainsKey(extension.Trim());

    /// <summary>Returns true when <paramref name="extension"/> is permitted for direct file proof uploads.</summary>
    public static bool IsSupportedUploadExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return false;
        }

        var clean = extension.Trim();
        return ExtensionMap.ContainsKey(clean) || DocumentAndImageExtensions.Contains(clean);
    }

    /// <summary>Returns the friendly display name for a language key (e.g., "cs" -> "C#").</summary>
    public static string GetDisplayName(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return "Plain Text";
        }

        var normalized = key.Trim().TrimStart('.');
        return KeyToDisplayMap.TryGetValue(normalized, out var label)
            ? label
            : normalized.ToUpperInvariant();
    }

    /// <summary>
    /// Detects language using file extension first, then falls back to source-code content heuristics.
    /// </summary>
    public static DetectedCodeLanguage Detect(string? fileName, string? content, string? explicitKey = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitKey) &&
            !string.Equals(explicitKey.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            var clean = explicitKey.Trim().TrimStart('.').ToLowerInvariant();
            return new DetectedCodeLanguage(clean, GetDisplayName(clean));
        }

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName.Trim());
            if (!string.IsNullOrWhiteSpace(ext) && ExtensionMap.TryGetValue(ext, out var byExt))
            {
                return byExt;
            }
        }

        return DetectFromContent(content);
    }

    /// <summary>Infers language solely from source-code syntax cues.</summary>
    public static DetectedCodeLanguage DetectFromContent(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new DetectedCodeLanguage("txt", "Plain Text");
        }

        var trimmed = content.Trim();
        var lower = trimmed.ToLowerInvariant();

        if ((trimmed.StartsWith('{') && trimmed.EndsWith('}')) || (trimmed.StartsWith('[') && trimmed.EndsWith(']')))
        {
            if (trimmed.Contains("\":", StringComparison.Ordinal))
            {
                return new DetectedCodeLanguage("json", "JSON");
            }
        }

        if (lower.StartsWith("<!doctype html") || lower.Contains("<html") || (lower.Contains("<div") && lower.Contains("</div>")))
        {
            return new DetectedCodeLanguage("html", "HTML");
        }

        if (lower.StartsWith("<?xml") || lower.Contains("<project sdk=") || (trimmed.StartsWith('<') && trimmed.Contains("</") && !lower.Contains("<div")))
        {
            return new DetectedCodeLanguage("xml", "XML");
        }

        if (trimmed.Contains("using System;", StringComparison.Ordinal) ||
            trimmed.Contains("namespace ", StringComparison.Ordinal) ||
            (trimmed.Contains("public ", StringComparison.Ordinal) && (trimmed.Contains(" => ", StringComparison.Ordinal) || trimmed.Contains("async Task", StringComparison.Ordinal))))
        {
            return new DetectedCodeLanguage("cs", "C#");
        }

        if (trimmed.Contains("System.out.println", StringComparison.Ordinal) ||
            trimmed.Contains("public static void main", StringComparison.Ordinal))
        {
            return new DetectedCodeLanguage("java", "Java");
        }

        if (trimmed.Contains("#include <", StringComparison.Ordinal) ||
            trimmed.Contains("std::", StringComparison.Ordinal))
        {
            return trimmed.Contains("std::", StringComparison.Ordinal) || trimmed.Contains("iostream", StringComparison.Ordinal)
                ? new DetectedCodeLanguage("cpp", "C++")
                : new DetectedCodeLanguage("c", "C");
        }

        if (trimmed.Contains("import React", StringComparison.Ordinal) ||
            (trimmed.Contains("return (", StringComparison.Ordinal) && trimmed.Contains("className=", StringComparison.Ordinal)))
        {
            return trimmed.Contains(": ", StringComparison.Ordinal) && trimmed.Contains("interface ", StringComparison.Ordinal)
                ? new DetectedCodeLanguage("tsx", "TSX")
                : new DetectedCodeLanguage("jsx", "JSX");
        }

        if ((trimmed.Contains("interface ", StringComparison.Ordinal) || trimmed.Contains(": string", StringComparison.Ordinal) || trimmed.Contains(": number", StringComparison.Ordinal)) &&
            (trimmed.Contains("export ", StringComparison.Ordinal) || trimmed.Contains("const ", StringComparison.Ordinal)))
        {
            return new DetectedCodeLanguage("ts", "TypeScript");
        }

        if (trimmed.Contains("const ", StringComparison.Ordinal) ||
            trimmed.Contains("function ", StringComparison.Ordinal) ||
            trimmed.Contains("console.log", StringComparison.Ordinal) ||
            trimmed.Contains("export default", StringComparison.Ordinal))
        {
            return new DetectedCodeLanguage("js", "JavaScript");
        }

        if (trimmed.Contains("def ", StringComparison.Ordinal) ||
            trimmed.Contains("elif ", StringComparison.Ordinal) ||
            (trimmed.Contains("import ", StringComparison.Ordinal) && !trimmed.Contains(';') && trimmed.Contains(':')))
        {
            return new DetectedCodeLanguage("py", "Python");
        }

        if (lower.Contains("select ") && (lower.Contains(" from ") || lower.Contains(" where ")) ||
            lower.Contains("create table ") ||
            lower.Contains("insert into "))
        {
            return new DetectedCodeLanguage("sql", "SQL");
        }

        if (trimmed.StartsWith("#!/bin/", StringComparison.Ordinal) || trimmed.StartsWith("#!/usr/bin/env", StringComparison.Ordinal))
        {
            return new DetectedCodeLanguage("sh", "Shell");
        }

        if (trimmed.Contains("$env:", StringComparison.Ordinal) || trimmed.Contains("Invoke-RestMethod", StringComparison.Ordinal))
        {
            return new DetectedCodeLanguage("ps1", "PowerShell");
        }

        if ((trimmed.Contains(":root", StringComparison.Ordinal) || trimmed.Contains("--", StringComparison.Ordinal)) &&
            trimmed.Contains('{') && trimmed.Contains(':') && trimmed.Contains(';'))
        {
            return new DetectedCodeLanguage("css", "CSS");
        }

        if (trimmed.StartsWith("# ", StringComparison.Ordinal) || trimmed.Contains("\n## ", StringComparison.Ordinal))
        {
            return new DetectedCodeLanguage("md", "Markdown");
        }

        return new DetectedCodeLanguage("txt", "Plain Text");
    }

    /// <summary>
    /// Generates a clean human-readable display title from a filename (preserving original filename separately).
    /// Example: "StudentCrudController.cs" -> "Student Crud Controller",
    /// "JHS-Completer-SHS-Graduate-Alumni-Tracking-System.pdf" -> "JHS Completer SHS Graduate Alumni Tracking System".
    /// </summary>
    public static string DeriveTitleFromFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Uploaded File";
        }

        var stem = Path.GetFileNameWithoutExtension(fileName.Trim());
        if (string.IsNullOrWhiteSpace(stem))
        {
            return Path.GetFileName(fileName.Trim());
        }

        // Split hyphens/underscores/dots and camelCase boundaries while keeping acronyms intact.
        var spaced = stem.Replace('-', ' ').Replace('_', ' ').Replace('.', ' ');
        spaced = System.Text.RegularExpressions.Regex.Replace(spaced, "(?<=[a-z0-9])(?=[A-Z])", " ");
        spaced = System.Text.RegularExpressions.Regex.Replace(spaced, "\\s+", " ").Trim();
        return string.IsNullOrWhiteSpace(spaced) ? fileName.Trim() : spaced;
    }
}
