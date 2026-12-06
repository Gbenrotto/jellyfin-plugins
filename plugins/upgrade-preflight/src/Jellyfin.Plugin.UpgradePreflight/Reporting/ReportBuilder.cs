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
        "Ready means a repository lists a release whose targetAbi is on the target's line and no newer than the target. "
        + "It shows the author built for that line, not that the plugin works. Always back up before a major upgrade.";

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
        Version target,
        IEnumerable<InstalledPlugin> installed,
        IEnumerable<RepositoryPackage> packages,
        IEnumerable<string> unreachableRepositories,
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
            .Select(p => Evaluate(p, target, listingsById.GetValueOrDefault(p.Id)))
            .ToList();

        var blockers = results.Count(r => r.Verdict is Verdict.NotYet or Verdict.Unknown);
        var normalisedTarget = VersionParsing.Normalise(target);

        return new PreflightReport(
            nowUtc,
            serverVersion.ToString(),
            normalisedTarget.ToString(),
            VersionLine.Of(normalisedTarget).ToString(),
            blockers == 0,
            blockers,
            results,
            unreachableRepositories.ToList(),
            Checklist,
            RuleNote);
    }

    internal static PluginResult Evaluate(InstalledPlugin plugin, Version target, List<RepositoryPackage>? listings)
    {
        if (plugin.IsBuiltIn)
        {
            return new PluginResult(
                plugin.Id, plugin.Name, plugin.Version, plugin.TargetAbi, plugin.Status,
                Verdict.BuiltIn, "Ships with the Jellyfin server and upgrades with it.",
                null, null, null, null, Array.Empty<string>());
        }

        if (listings is null || listings.Count == 0)
        {
            var reason = "Not listed in any configured repository (installed by hand, or its repository was removed). Cannot be checked.";
            if (VersionParsing.TryParse(plugin.TargetAbi, out var abi)
                && VersionLine.Of(abi) != VersionLine.Of(VersionParsing.Normalise(target)))
            {
                reason += string.Create(
                    CultureInfo.InvariantCulture,
                    $" It was built for {VersionLine.Of(abi)}, so it will almost certainly need a rebuild.");
            }

            return new PluginResult(
                plugin.Id, plugin.Name, plugin.Version, plugin.TargetAbi, plugin.Status,
                Verdict.Unknown, reason, null, null, null, null, Array.Empty<string>());
        }

        var repositories = listings.Select(l => l.RepositoryName).Distinct().ToList();
        var releases = listings
            .SelectMany(l => l.Releases)
            .Select(r => (Release: r, Number: VersionParsing.TryParse(r.Version, out var v) ? v : null))
            .Where(x => x.Number is not null)
            .OrderByDescending(x => x.Number)
            .ToList();

        var newest = releases.Count > 0 ? releases[0].Release : null;
        var compatible = releases.FirstOrDefault(x => CompatibilityRule.IsCompatible(x.Release.TargetAbi, target)).Release;

        if (compatible is not null)
        {
            return new PluginResult(
                plugin.Id, plugin.Name, plugin.Version, plugin.TargetAbi, plugin.Status,
                Verdict.Ready,
                string.Create(CultureInfo.InvariantCulture, $"Release {compatible.Version} targets {compatible.TargetAbi}."),
                compatible.Version, newest?.Version, newest?.TargetAbi, newest?.Timestamp, repositories);
        }

        var notYet = newest is null
            ? "Listed, but the repository gives no usable releases."
            : string.Create(
                CultureInfo.InvariantCulture,
                $"No release for {VersionLine.Of(VersionParsing.Normalise(target))} yet. Newest is {newest.Version} (targets {newest.TargetAbi ?? "nothing stated"}).");

        return new PluginResult(
            plugin.Id, plugin.Name, plugin.Version, plugin.TargetAbi, plugin.Status,
            Verdict.NotYet, notYet, null, newest?.Version, newest?.TargetAbi, newest?.Timestamp, repositories);
    }
}
