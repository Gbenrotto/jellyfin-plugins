using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>The verdict for one installed plugin.</summary>
public enum Verdict
{
    /// <summary>A repository lists a release built for the target line.</summary>
    Ready,

    /// <summary>A repository lists the plugin, but no release is built for the target line yet.</summary>
    NotYet,

    /// <summary>No configured repository lists the plugin, so nothing can be checked.</summary>
    Unknown,

    /// <summary>Shipped inside the server, so it upgrades with the server. Never a blocker.</summary>
    BuiltIn
}

/// <summary>The result for one installed plugin.</summary>
public sealed record PluginResult(
    Guid Id,
    string Name,
    string InstalledVersion,
    string? InstalledTargetAbi,
    string Status,
    Verdict Verdict,
    string Reason,
    string? CompatibleVersion,
    string? NewestVersion,
    string? NewestTargetAbi,
    string? NewestTimestamp,
    IReadOnlyList<string> Repositories);

/// <summary>The full preflight report.</summary>
public sealed record PreflightReport(
    DateTime GeneratedUtc,
    string ServerVersion,
    string TargetVersion,
    string TargetLine,
    bool SafeToUpgrade,
    int BlockerCount,
    IReadOnlyList<PluginResult> Plugins,
    IReadOnlyList<string> UnreachableRepositories,
    IReadOnlyList<string> BackupChecklist,
    string RuleNote);
