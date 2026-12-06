using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>The verdict for one installed plugin. Serialised by name, so the order here does not matter.</summary>
public enum Verdict
{
    /// <summary>A build declared for the target line is installed already, or Jellyfin's updater will install one after the upgrade.</summary>
    Ready,

    /// <summary>A build declared for the target line exists, but Jellyfin will not install it by itself: install it by hand after upgrading.</summary>
    ManualInstall,

    /// <summary>Listed in a repository, but no release is declared for the target line. It may still load; nothing confirms it.</summary>
    NotYet,

    /// <summary>Not listed in any repository that could be read, so nothing can be checked.</summary>
    Unknown,

    /// <summary>Shipped inside the server, so it upgrades with the server.</summary>
    BuiltIn
}

/// <summary>The result for one installed plugin.</summary>
public sealed record PluginResult
{
    /// <summary>Gets the plugin ID.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the plugin name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the installed version.</summary>
    public required string InstalledVersion { get; init; }

    /// <summary>Gets the targetAbi in the installed plugin's meta.json.</summary>
    public string? InstalledTargetAbi { get; init; }

    /// <summary>Gets the status shown to the admin.</summary>
    public required string Status { get; init; }

    /// <summary>Gets the verdict.</summary>
    public required Verdict Verdict { get; init; }

    /// <summary>Gets a value indicating whether this plugin blocks a safe upgrade.</summary>
    public required bool IsBlocker { get; init; }

    /// <summary>Gets the explanation shown to the admin.</summary>
    public required string Reason { get; init; }

    /// <summary>Gets the release declared for the target line that the verdict refers to.</summary>
    public string? CompatibleVersion { get; init; }

    /// <summary>Gets the newest listed release.</summary>
    public string? NewestVersion { get; init; }

    /// <summary>Gets the targetAbi of the newest listed release.</summary>
    public string? NewestTargetAbi { get; init; }

    /// <summary>Gets the timestamp of the newest listed release.</summary>
    public string? NewestTimestamp { get; init; }

    /// <summary>Gets the repositories that list this plugin.</summary>
    public IReadOnlyList<string> Repositories { get; init; } = Array.Empty<string>();
}

/// <summary>The full preflight report.</summary>
public sealed record PreflightReport
{
    /// <summary>Gets when the report was built (UTC).</summary>
    public required DateTime GeneratedUtc { get; init; }

    /// <summary>Gets the server version the report was built on.</summary>
    public required string ServerVersion { get; init; }

    /// <summary>Gets the target as shown to people, e.g. "13.x" or "12.4".</summary>
    public required string Target { get; init; }

    /// <summary>Gets a value indicating whether the target is a whole line.</summary>
    public required bool TargetIsWholeLine { get; init; }

    /// <summary>Gets the target's line, e.g. "12.x".</summary>
    public required string TargetLine { get; init; }

    /// <summary>Gets a value indicating whether no plugin blocks the upgrade.</summary>
    public required bool SafeToUpgrade { get; init; }

    /// <summary>Gets the number of blocking plugins.</summary>
    public required int BlockerCount { get; init; }

    /// <summary>Gets the names of the blocking plugins.</summary>
    public required IReadOnlyList<string> Blockers { get; init; }

    /// <summary>Gets the number of plugins to install by hand after upgrading.</summary>
    public required int ManualInstallCount { get; init; }

    /// <summary>Gets warnings about the whole server, e.g. a repository that will make Jellyfin's update task fail.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>Gets the results, blockers first, then by name.</summary>
    public required IReadOnlyList<PluginResult> Plugins { get; init; }

    /// <summary>Gets the repositories that could not be read.</summary>
    public required IReadOnlyList<string> UnreachableRepositories { get; init; }

    /// <summary>Gets what to back up before upgrading.</summary>
    public required IReadOnlyList<string> BackupChecklist { get; init; }

    /// <summary>Gets the rule in plain words.</summary>
    public required string RuleNote { get; init; }
}
