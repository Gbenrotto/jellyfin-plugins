using System;
using System.Diagnostics.CodeAnalysis;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// Parses version strings from repository manifests the way Jellyfin does
/// (System.Version, at least two parts).
/// </summary>
/// <remarks>
/// System.Version treats missing parts as -1, so "13.0" sorts below "13.0.0.0".
/// <see cref="TryParseStrict"/> pads to four parts, for targetAbi checks against a target
/// version (where padding never changes Jellyfin's answer). <see cref="TryParseAsJellyfin"/>
/// keeps the parts as written, for comparing release and installed versions, where Jellyfin's
/// updater does see "1.2" and "1.2.0.0" as different. Text the admin types is parsed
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

    /// <summary>
    /// Parses a release or installed version exactly as Jellyfin's updater does, without padding,
    /// so comparisons and sort order match it ("1.2" &lt; "1.2.0" &lt; "1.2.0.0").
    /// </summary>
    public static bool TryParseAsJellyfin(string? text, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        return !string.IsNullOrEmpty(text) && Version.TryParse(text, out version);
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
