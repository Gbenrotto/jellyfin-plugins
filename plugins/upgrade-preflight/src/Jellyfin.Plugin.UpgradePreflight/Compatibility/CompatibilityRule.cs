using System;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// Decides whether a plugin build is expected to load on a target server version.
/// </summary>
/// <remarks>
/// The server's own check is a floor only: it loads a plugin when
/// server version >= targetAbi. A build for an older line passes that check and then
/// fails when its assemblies load. So this rule adds the missing ceiling: the build
/// must be on the same line as the target, and no newer than the target.
/// A "true" here means the author built for that line. It does not prove the
/// plugin works.
/// </remarks>
public static class CompatibilityRule
{
    /// <summary>Returns true when a build with this targetAbi is expected to load on the target.</summary>
    public static bool IsCompatible(string? targetAbi, Version target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!VersionParsing.TryParse(targetAbi, out var abi))
        {
            // No usable targetAbi: we cannot say, so never claim compatibility.
            return false;
        }

        var normalisedTarget = VersionParsing.Normalise(target);
        return VersionLine.Of(abi) == VersionLine.Of(normalisedTarget)
            && abi <= normalisedTarget;
    }
}
