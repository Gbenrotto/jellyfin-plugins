using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.UpgradePreflight.Reporting;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// Imitates Jellyfin's "Update Plugins" task on the target server, to predict which release
/// it would install for one plugin.
/// </summary>
/// <remarks>
/// From InstallationManager (10.11.11 and 12.4):
/// 1. Disabled plugins and plugins with auto-update off are skipped.
/// 2. Listings for the same plugin ID are combined in repository order.
/// 3. Releases the server would not accept are dropped (no line check).
/// 4. Releases are sorted by version, newest first. The sort is stable, so when two releases
///    share a version number the one listed first (repository order, then manifest order) wins.
/// 5. The first release newer than the installed version is installed.
/// </remarks>
public static class UpdaterModel
{
    /// <summary>
    /// Returns the release the updater would install, or null if it would install nothing.
    /// </summary>
    /// <param name="plugin">The installed plugin.</param>
    /// <param name="releasesInListingOrder">Every release for this plugin, in repository order then manifest order.</param>
    /// <param name="target">The target server.</param>
    public static PackageRelease? WouldInstall(InstalledPlugin plugin, IReadOnlyList<PackageRelease> releasesInListingOrder, UpgradeTarget target)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(releasesInListingOrder);
        if (!plugin.IsEnabled || !plugin.AutoUpdate)
        {
            return null;
        }

        VersionParsing.TryParseAsJellyfin(plugin.Version, out var installed);

        var candidates = new List<(PackageRelease Release, Version Number)>();
        foreach (var release in releasesInListingOrder)
        {
            if (VersionParsing.TryParseAsJellyfin(release.Version, out var number)
                && CompatibilityRule.ServerWouldOffer(release.TargetAbi, target))
            {
                candidates.Add((release, number));
            }
        }

        // OrderByDescending is a stable sort, like the one Jellyfin uses.
        return candidates
            .OrderByDescending(c => c.Number)
            .Where(c => installed is null || c.Number > installed)
            .Select(c => c.Release)
            .FirstOrDefault();
    }
}
