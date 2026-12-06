using System;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// The two questions the report asks about a single release.
/// </summary>
public static class CompatibilityRule
{
    /// <summary>
    /// Is this release declared for the target's line? True when its targetAbi parses, is on
    /// the target's line, and the target server will accept it.
    /// True means the author built for that line. It does not prove the plugin works.
    /// </summary>
    public static bool IsBuiltFor(string? targetAbi, UpgradeTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return VersionParsing.TryParseStrict(targetAbi, out var abi)
            && VersionLine.Of(abi) == target.Line
            && target.Accepts(abi);
    }

    /// <summary>
    /// Would Jellyfin's catalogue on the target server offer this release? Jellyfin drops a
    /// release only when its targetAbi parses and is newer than the server; empty or
    /// unparseable values are kept.
    /// </summary>
    public static bool ServerWouldOffer(string? targetAbi, UpgradeTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return !VersionParsing.TryParseStrict(targetAbi, out var abi) || target.Accepts(abi);
    }

    /// <summary>
    /// Would this targetAbi crash Jellyfin's "Update Plugins" task? The updater calls
    /// Version.Parse on every non-empty targetAbi, which throws on values like "12" or "v12.0".
    /// </summary>
    public static bool BreaksUpdater(string? targetAbi) =>
        !string.IsNullOrEmpty(targetAbi) && !VersionParsing.TryParseStrict(targetAbi, out _);
}
