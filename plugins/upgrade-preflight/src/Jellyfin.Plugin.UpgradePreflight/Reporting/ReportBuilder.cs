using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>
/// Turns installed plugins plus repository listings into a report.
/// Pure logic: no I/O, so it is fully unit tested.
/// </summary>
public static class ReportBuilder
{
    /// <summary>Plain-words statement of the rule, shown on the page and in the JSON.</summary>
    public const string RuleNote =
        "Ready means a build declared for the target's line (its targetAbi) is installed already, or Jellyfin's updater will install one after the upgrade. "
        + "It shows the author built for that line, not that the plugin works. "
        + "Not yet means nothing is declared for that line: the plugin may still load, but nothing confirms it. Always back up before a major upgrade.";

    private static readonly string[] Checklist =
    {
        "Stop Jellyfin, then copy the whole data directory (it holds the database and plugin folders).",
        "Copy the whole config directory.",
        "Save this report as JSON alongside the backup, so you know which plugin versions you had.",
        "Test that the backup restores before you upgrade. After a major upgrade migrates the database, restoring the backup is the only way back."
    };

    /// <summary>Builds the report.</summary>
    /// <param name="serverVersion">This server's version.</param>
    /// <param name="target">The upgrade target.</param>
    /// <param name="installed">Installed plugins.</param>
    /// <param name="packages">Repository listings, in repository order then manifest order.</param>
    /// <param name="unreachableRepositories">Repositories that could not be read.</param>
    /// <param name="nowUtc">The time to stamp on the report.</param>
    public static PreflightReport Build(
        Version serverVersion,
        UpgradeTarget target,
        IEnumerable<InstalledPlugin> installed,
        IEnumerable<RepositoryPackage> packages,
        IReadOnlyCollection<string> unreachableRepositories,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(serverVersion);
        ArgumentNullException.ThrowIfNull(target);

        var installedList = installed.ToList();
        var listingsById = packages.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.ToList());
        var sameLine = target.Line == VersionLine.Of(serverVersion);

        // One unparseable targetAbi in a listing the updater reads makes Jellyfin's whole
        // "Update Plugins" task fail, so no plugin gets updated automatically.
        var warnings = new List<string>();
        foreach (var plugin in installedList.Where(p => p.IsEnabled && p.AutoUpdate && !p.IsBuiltIn))
        {
            foreach (var listing in listingsById.GetValueOrDefault(plugin.Id) ?? new List<RepositoryPackage>())
            {
                var bad = listing.Releases.FirstOrDefault(r => CompatibilityRule.BreaksUpdater(r.TargetAbi));
                if (bad is not null)
                {
                    warnings.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"Repository \"{listing.RepositoryName}\" lists {plugin.Name} {bad.Version} with targetAbi \"{bad.TargetAbi}\", which Jellyfin cannot read. Jellyfin's \"Update Plugins\" task will fail, so no plugin will update automatically: install updates by hand."));
                }
            }
        }

        var updaterWillFail = warnings.Count > 0;

        var results = installedList
            .Select(p => Evaluate(p, target, listingsById.GetValueOrDefault(p.Id), unreachableRepositories.Count, sameLine, updaterWillFail))
            .OrderByDescending(r => r.IsBlocker)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.InstalledVersion, StringComparer.Ordinal)
            .ToList();

        var blockers = results.Where(r => r.IsBlocker).Select(r => r.Name).ToList();

        return new PreflightReport
        {
            GeneratedUtc = nowUtc,
            ServerVersion = serverVersion.ToString(),
            Target = target.ToString(),
            TargetIsWholeLine = target.IsWholeLine,
            TargetLine = target.Line.ToString(),
            SafeToUpgrade = blockers.Count == 0,
            BlockerCount = blockers.Count,
            Blockers = blockers,
            ManualInstallCount = results.Count(r => r.Verdict == Verdict.ManualInstall),
            Warnings = warnings,
            Plugins = results,
            UnreachableRepositories = unreachableRepositories.ToList(),
            BackupChecklist = Checklist,
            RuleNote = RuleNote
        };
    }

    internal static PluginResult Evaluate(
        InstalledPlugin plugin,
        UpgradeTarget target,
        List<RepositoryPackage>? listings,
        int unreachableCount,
        bool sameLine,
        bool updaterWillFail)
    {
        if (plugin.IsBuiltIn)
        {
            return Make(plugin, Verdict.BuiltIn, blocks: false, "Ships with the Jellyfin server and upgrades with it.");
        }

        // Does the installed build itself declare the target line? (Not if the server wrote its meta.json.)
        var installedIsBuiltFor = plugin.HasManifestFile && CompatibilityRule.IsBuiltFor(plugin.TargetAbi, target);
        VersionParsing.TryParseAsJellyfin(plugin.Version, out var installedVersion);

        // A plugin that already runs on this line cannot be broken by a patch upgrade within it.
        var runsOnThisLineNow = sameLine && plugin.IsLoaded;

        if (listings is null || listings.Count == 0)
        {
            if (installedIsBuiltFor)
            {
                return Make(plugin, Verdict.Ready, blocks: false, $"Not in any repository, but the installed build is declared for {VersionParsing.DescribeAbi(plugin.TargetAbi)}.");
            }

            var reason = unreachableCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Not listed in any repository that could be read ({unreachableCount} could not be read). Cannot be checked.")
                : "Not listed in any configured repository (installed by hand, or its repository was removed). Cannot be checked.";

            if (!plugin.HasManifestFile)
            {
                reason += " It was installed without a meta.json, so its target version is unknown.";
            }
            else if (VersionParsing.TryParseStrict(plugin.TargetAbi, out var abi) && VersionLine.Of(abi) != target.Line)
            {
                reason += $" Its meta.json declares {VersionLine.Of(abi)}, not {target.Line}; it may need a rebuild.";
            }

            return Make(plugin, Verdict.Unknown, blocks: !runsOnThisLineNow, reason + (runsOnThisLineNow ? " It runs on this line now, so it does not block." : string.Empty));
        }

        // Every release in listing order: repository order, then manifest order.
        var releases = listings.SelectMany(l => l.Releases).ToList();
        var repositories = listings.Select(l => l.RepositoryName).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var nameNote = NameMismatchNote(plugin, listings);

        var numbered = Numbered(releases);
        var newest = numbered.Count > 0 ? numbered[0].Release : null;
        var compatible = numbered.FirstOrDefault(r => CompatibilityRule.IsBuiltFor(r.Release.TargetAbi, target));

        PluginResult Listed(Verdict verdict, bool blocks, string reason, PackageRelease? release) => Make(plugin, verdict, blocks, reason + nameNote) with
        {
            CompatibleVersion = release?.Version,
            NewestVersion = newest?.Version,
            NewestTargetAbi = newest?.TargetAbi,
            NewestTimestamp = newest?.Timestamp,
            Repositories = repositories
        };

        // 1. The installed build already declares the target line, and nothing newer for it is listed.
        if (installedIsBuiltFor && (compatible.Release is null || (installedVersion is not null && installedVersion >= compatible.Number)))
        {
            return Listed(Verdict.Ready, blocks: false, $"Already installed: {plugin.Version} is declared for {VersionParsing.DescribeAbi(plugin.TargetAbi)}.", null);
        }

        // 2. Nothing is declared for the target line.
        if (compatible.Release is null)
        {
            var notYet = newest is null
                ? "Listed, but the repository gives no usable releases."
                : $"No release is declared for {target.Line} yet. Newest is {newest.Version} (declared for {VersionParsing.DescribeAbi(newest.TargetAbi)}). It may still load, but nothing confirms it.";
            return Listed(Verdict.NotYet, blocks: !runsOnThisLineNow, notYet + (runsOnThisLineNow ? " It runs on this line now, so it does not block." : string.Empty), null);
        }

        // 3. A release for the target line exists. Will Jellyfin install it by itself?
        var pick = updaterWillFail ? null : UpdaterModel.WouldInstall(plugin, releases, target);
        if (pick is not null && CompatibilityRule.IsBuiltFor(pick.TargetAbi, target))
        {
            return Listed(Verdict.Ready, blocks: false, $"Release {pick.Version} is declared for {VersionParsing.DescribeAbi(pick.TargetAbi)}; Jellyfin's updater should install it after the upgrade.", pick);
        }

        // The installed build is already declared for the target, and the updater would leave it
        // alone: the upgrade is safe for this plugin; a newer build is optional.
        if (installedIsBuiltFor && pick is null)
        {
            var cause = updaterWillFail ? "Jellyfin's update task will fail on this server"
                : !plugin.IsEnabled ? "Jellyfin does not update disabled plugins"
                : !plugin.AutoUpdate ? "auto-update is off for this plugin"
                : "the updater will not pick it";
            return Listed(
                Verdict.Ready,
                blocks: false,
                $"Already installed: {plugin.Version} is declared for {VersionParsing.DescribeAbi(plugin.TargetAbi)}. Newer release {compatible.Release.Version} is listed, but {cause}; install it by hand if you want it.",
                compatible.Release);
        }

        string why;
        if (updaterWillFail)
        {
            why = "Jellyfin's update task will fail on this server (see the warning above)";
        }
        else if (!plugin.IsEnabled)
        {
            why = "Jellyfin does not update disabled plugins";
        }
        else if (!plugin.AutoUpdate)
        {
            why = "auto-update is off for this plugin";
        }
        else if (pick is not null)
        {
            why = $"the updater would install {pick.Version} (declared for {VersionParsing.DescribeAbi(pick.TargetAbi)}) instead";
        }
        else if (installedVersion is not null && compatible.Number < installedVersion)
        {
            why = $"it is older than the installed {plugin.Version}, which is declared for {VersionParsing.DescribeAbi(plugin.TargetAbi)}. Either check {plugin.Version} still works after upgrading, or reinstall {compatible.Release.Version}";
            return Listed(Verdict.ManualInstall, blocks: false, $"Release {compatible.Release.Version} is declared for {VersionParsing.DescribeAbi(compatible.Release.TargetAbi)}, but {why}.", compatible.Release);
        }
        else
        {
            why = "it is not newer than the installed version, so the updater skips it";
        }

        return Listed(
            Verdict.ManualInstall,
            blocks: false,
            $"Release {compatible.Release.Version} is declared for {VersionParsing.DescribeAbi(compatible.Release.TargetAbi)}, but {why}. Install {compatible.Release.Version} by hand after upgrading.",
            compatible.Release);
    }

    /// <summary>Releases with a version Jellyfin can read, newest first; ties keep listing order (a stable sort, as Jellyfin's).</summary>
    private static List<(PackageRelease Release, Version Number)> Numbered(IEnumerable<PackageRelease> releases)
    {
        var list = new List<(PackageRelease Release, Version Number)>();
        foreach (var release in releases)
        {
            if (VersionParsing.TryParseAsJellyfin(release.Version, out var number))
            {
                list.Add((release, number));
            }
        }

        return list.OrderByDescending(r => r.Number).ToList();
    }

    /// <summary>Some repositories reuse one ID for different plugins; say so when the listed name differs.</summary>
    private static string NameMismatchNote(InstalledPlugin plugin, List<RepositoryPackage> listings)
    {
        if (listings.Any(l => string.Equals(l.Name, plugin.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return string.Empty;
        }

        return $" Note: the repository lists this ID as \"{listings[0].Name}\", not \"{plugin.Name}\"; check it is the same plugin.";
    }

    /// <summary>A result with the common fields filled in. Disabled plugins never block.</summary>
    private static PluginResult Make(InstalledPlugin plugin, Verdict verdict, bool blocks, string reason) => new()
    {
        Id = plugin.Id,
        Name = plugin.Name,
        InstalledVersion = plugin.Version,
        InstalledTargetAbi = plugin.TargetAbi,
        Status = plugin.Status,
        Verdict = verdict,
        IsBlocker = blocks && plugin.IsEnabled,
        Reason = plugin.IsEnabled || verdict == Verdict.BuiltIn ? reason : reason + " (Disabled, so it does not block the upgrade.)"
    };
}
