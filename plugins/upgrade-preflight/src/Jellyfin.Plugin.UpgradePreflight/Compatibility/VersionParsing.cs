using System;
using System.Diagnostics.CodeAnalysis;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// Parses version strings from repository manifests exactly the way Jellyfin does
/// (System.Version, at least two parts), then pads them to four parts.
/// </summary>
/// <remarks>
/// System.Version treats missing parts as -1, so "13.0" sorts below "13.0.0.0".
/// Padding every version to four parts avoids that trap. Text the admin types is parsed
/// separately, more leniently, by <see cref="UpgradeTarget.TryParse"/>.
/// </remarks>
public static class VersionParsing
{
    /// <summary>Parses a manifest value (targetAbi or version) the way Jellyfin does.</summary>
    public static bool TryParseStrict(string? text, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        if (string.IsNullOrEmpty(text) || !Version.TryParse(text, out var parsed))
        {
            return false;
        }

        version = Pad(parsed);
        return true;
    }

    /// <summary>Describes a targetAbi for people: "12.0.0.0", "nothing stated", or the raw text if it is not a version.</summary>
    public static string DescribeAbi(string? text) =>
        TryParseStrict(text, out var v) ? v.ToString() : (string.IsNullOrEmpty(text) ? "nothing stated" : $"\"{text}\"");

    private static Version Pad(Version v) => new(
        v.Major,
        Math.Max(v.Minor, 0),
        Math.Max(v.Build, 0),
        Math.Max(v.Revision, 0));
}
