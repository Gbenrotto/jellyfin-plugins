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
        "Ready means a repository lists a release declared for the target's line (targetAbi on that line and no newer than the target), "
        + "and Jellyfin's updater will pick it. It shows the author built for that line, not that the plugin works. "
        + "Not yet means nothing is declared for that line: the plugin may still load, but nothing confirms it. Always back up before a major upgrade.";

    private static readonly string[] Checklist =
    {
        "Stop Jellyfin, then copy the whole data directory (it holds the database and plugin folders).",
        "Copy the whole config directory.",
        "Save this report as JSON alongside the backup, so you know which plugin versions you had.",
        "Test that the backup restores before you upgrade. After a major upgrade migrates the database, restoring the backup is the only way back."
    };

    /// <summary>Builds the report.</summary>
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

        // One plugin can be listed by several repositories; group listings by plugin ID.
        var listingsById = packages
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.ToList());

        var results = installed
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Version, StringComparer.Ordinal)
            .Select(p => Evaluate(p, target, listingsById.GetValueOrDefault(p.Id), unreachableRepositories.Count))
            .ToList();

        var blockers = results.Count(r => r.IsBlocker);

        return new PreflightReport(
            nowUtc,
            serverVersion.ToString(),
            target.ToString(),
            target.IsWholeLine,
            target.Line.ToString(),
            blockers == 0,
            blockers,
            results.Count(r => r.Verdict == Verdict.ManualInstall),
            results,
            unreachableRepositories.ToList(),
            Checklist,
            RuleNote);
    }

    internal static PluginResult Evaluate(InstalledPlugin plugin, UpgradeTarget target, List<RepositoryPackage>? listings, int unreachableCount)
    {
        PluginResult Result(Verdict verdict, bool blocker, string reason, string? compatible = null, PackageRelease? newest = null, IReadOnlyList<string>? repos = null)
            => new(
                plugin.Id, plugin.Name, plugin.Version, plugin.TargetAbi, plugin.Status,
                verdict,
                blocker && plugin.IsEnabled,
                plugin.IsEnabled ? reason : reason + " (Disabled, so it does not block the upgrade.)",
                compatible, newest?.Version, newest?.TargetAbi, newest?.Timestamp,
                repos ?? Array.Empty<string>());

        if (plugin.IsBuiltIn)
        {
            return Result(Verdict.BuiltIn, false, "Ships with the Jellyfin server and upgrades with it.");
        }

        if (listings is null || listings.Count == 0)
        {
            var reason = unreachableCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Not listed in any repository that could be read ({unreachableCount} could not be read). Cannot be checked.")
                : "Not listed in any configured repository (installed by hand, or its repository was removed). Cannot be checked.";

            if (!plugin.HasManifestFile)
            {
                reason += " It was installed without a meta.json, so its target version is unknown.";
            }
            else if (VersionParsing.TryParseStrict(plugin.TargetAbi, out var abi) && VersionLine.Of(abi) != target.Line)
            {
                reason += string.Create(
                    CultureInfo.InvariantCulture,
                    $" Its meta.json declares {VersionLine.Of(abi)}, not {target.Line}; it may need a rebuild.");
            }

            return Result(Verdict.Unknown, true, reason);
        }

        var repositories = listings.Select(l => l.RepositoryName).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();

        // Releases with a usable version number, newest first. Ties (the same version number
        // published for two lines) are broken by the highest targetAbi, so the order never
        // depends on repository order.
        var releases = listings
            .SelectMany(l => l.Releases)
            .Select(r => (Release: r, Number: VersionParsing.TryParseStrict(r.Version, out var v) ? v : null, Abi: VersionParsing.TryParseStrict(r.TargetAbi, out var a) ? a : new Version(0, 0, 0, 0)))
            .Where(x => x.Number is not null)
            .OrderByDescending(x => x.Number)
            .ThenByDescending(x => x.Abi)
            .ToList();

        var newest = releases.Count > 0 ? releases[0].Release : null;
        var compatible = releases.FirstOrDefault(x => CompatibilityRule.IsBuiltFor(x.Release.TargetAbi, target));

        if (compatible.Release is not null)
        {
            // What Jellyfin's updater would pick on the new server: the highest version it would
            // offer (targetAbi empty or <= server) that is newer than the installed version.
            // It applies no line check, so it can pick an old-line build, or nothing at all.
            VersionParsing.TryParseStrict(plugin.Version, out var installedVersion);
            var updaterPick = plugin.AutoUpdate
                ? releases.FirstOrDefault(x =>
                    CompatibilityRule.ServerWouldOffer(x.Release.TargetAbi, target)
                    && (installedVersion is null || x.Number > installedVersion)).Release
                : null;

            if (updaterPick is not null && CompatibilityRule.IsBuiltFor(updaterPick.TargetAbi, target))
            {
                return Result(
                    Verdict.Ready,
                    false,
                    string.Create(CultureInfo.InvariantCulture, $"Release {updaterPick.Version} is declared for {VersionParsing.Display(updaterPick.TargetAbi)}; Jellyfin's updater should pick it after the upgrade."),
                    updaterPick.Version, newest, repositories);
            }

            var why = !plugin.AutoUpdate
                ? "auto-update is off for this plugin"
                : updaterPick is null
                    ? "it is not newer than the installed version, so the updater skips it"
                    : string.Create(CultureInfo.InvariantCulture, $"the updater would pick {updaterPick.Version} (declared for {VersionParsing.Display(updaterPick.TargetAbi)}) instead");

            return Result(
                Verdict.ManualInstall,
                false,
                string.Create(CultureInfo.InvariantCulture, $"Release {compatible.Release.Version} is declared for {VersionParsing.Display(compatible.Release.TargetAbi)}, but {why}. Install {compatible.Release.Version} by hand after upgrading."),
                compatible.Release.Version, newest, repositories);
        }

        var notYet = newest is null
            ? "Listed, but the repository gives no usable releases."
            : string.Create(
                CultureInfo.InvariantCulture,
                $"No release is declared for {target.Line} yet. Newest is {newest.Version} (declared for {VersionParsing.Display(newest.TargetAbi)}). It may still load, but nothing confirms it.");

        return Result(Verdict.NotYet, true, notYet, null, newest, repositories);
    }
}
