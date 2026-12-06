using System;
using System.Diagnostics.CodeAnalysis;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// Parses version strings into four-part versions.
/// </summary>
/// <remarks>
/// System.Version treats missing parts as -1, so "13.0" sorts below "13.0.0.0".
/// Padding every version to four parts avoids that trap.
/// </remarks>
public static class VersionParsing
{
    /// <summary>Parses "12", "12.4", "12.4.0" or "12.4.0.0" into a four-part version.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim().TrimStart('v', 'V');
        if (!trimmed.Contains('.', StringComparison.Ordinal))
        {
            trimmed += ".0";
        }

        if (!Version.TryParse(trimmed, out var parsed))
        {
            return false;
        }

        version = Normalise(parsed);
        return true;
    }

    /// <summary>Pads a version to four parts, replacing missing parts with 0.</summary>
    public static Version Normalise(Version v) => new(
        v.Major,
        Math.Max(v.Minor, 0),
        Math.Max(v.Build, 0),
        Math.Max(v.Revision, 0));
}
