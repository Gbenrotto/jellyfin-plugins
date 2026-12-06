using System;
using System.Diagnostics.CodeAnalysis;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// Parses version strings into four-part versions.
/// </summary>
/// <remarks>
/// System.Version treats missing parts as -1, so "13.0" sorts below "13.0.0.0".
/// Padding every version to four parts avoids that trap.
/// Two parsers on purpose: manifest values are parsed exactly as the server parses them
/// (so "12" or "v12.0" count as unparseable, which is how Jellyfin sees them), while
/// text the admin types is parsed leniently.
/// </remarks>
public static class VersionParsing
{
    /// <summary>Parses a manifest value (targetAbi or version) the way Jellyfin does: System.Version, at least two parts.</summary>
    public static bool TryParseStrict(string? text, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        if (string.IsNullOrEmpty(text) || !Version.TryParse(text, out var parsed))
        {
            return false;
        }

        version = Normalise(parsed);
        return true;
    }

    /// <summary>Normalises a manifest value to "Major.Minor.Build.Revision", or returns the input when unparseable.</summary>
    public static string Display(string? text) =>
        TryParseStrict(text, out var v) ? v.ToString() : (string.IsNullOrEmpty(text) ? "nothing stated" : text);

    /// <summary>Pads a version to four parts, replacing missing parts with 0.</summary>
    public static Version Normalise(Version v) => new(
        v.Major,
        Math.Max(v.Minor, 0),
        Math.Max(v.Build, 0),
        Math.Max(v.Revision, 0));
}
