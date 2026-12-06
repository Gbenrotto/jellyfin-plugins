using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>The verdict for one installed plugin. Values are serialised by name, so order does not matter.</summary>
public enum Verdict
{
    /// <summary>A release is declared for the target line, and Jellyfin's updater will pick it after the upgrade.</summary>
    Ready,

    /// <summary>A release is declared for the target line, but Jellyfin will not install it by itself: install it by hand after upgrading.</summary>
    ManualInstall,

    /// <summary>Listed in a repository, but no release is declared for the target line. It may still load; nothing confirms it.</summary>
    NotYet,

    /// <summary>Not listed in any repository that could be read, so nothing can be checked.</summary>
    Unknown,

    /// <summary>Shipped inside the server, so it upgrades with the server.</summary>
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
    bool IsBlocker,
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
    string Target,
    bool TargetIsWholeLine,
    string TargetLine,
    bool SafeToUpgrade,
    int BlockerCount,
    int ManualInstallCount,
    IReadOnlyList<PluginResult> Plugins,
    IReadOnlyList<string> UnreachableRepositories,
    IReadOnlyList<string> BackupChecklist,
    string RuleNote,
    string PluginsFingerprint = "");
