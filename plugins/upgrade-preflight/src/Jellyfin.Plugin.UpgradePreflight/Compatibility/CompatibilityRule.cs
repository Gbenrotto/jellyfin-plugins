using System;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// Decides whether a plugin release is built for the target line.
/// </summary>
/// <remarks>
/// The server's own check is a floor only: it loads a plugin when
/// server version >= targetAbi. A build for an older line passes that check; whether it
/// then works depends on which server interfaces it uses, so it is "unverified", not
/// "broken". This rule answers a narrower question: did the author declare a build for
/// the target's line, no newer than the target? A "true" here means the author built
/// for that line. It does not prove the plugin works.
/// </remarks>
public static class CompatibilityRule
{
    /// <summary>Returns true when a release with this targetAbi is declared for the target's line and will load on it.</summary>
    public static bool IsBuiltFor(string? targetAbi, UpgradeTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!VersionParsing.TryParseStrict(targetAbi, out var abi))
        {
            // Missing or unparseable: the server treats these as "any version", so the
            // author has declared nothing we can check. Never claim a line for it.
            return false;
        }

        return VersionLine.Of(abi) == target.Line && abi <= target.EffectiveServerVersion;
    }

    /// <summary>
    /// Imitates Jellyfin's own filter on the new server: a release is offered when its
    /// targetAbi is empty, or parses and is no newer than the server.
    /// </summary>
    public static bool ServerWouldOffer(string? targetAbi, UpgradeTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrEmpty(targetAbi))
        {
            return true;
        }

        // Jellyfin's catalogue treats unparseable values as 0.0.0.1 (offered everywhere).
        return !VersionParsing.TryParseStrict(targetAbi, out var abi) || abi <= target.EffectiveServerVersion;
    }
}
