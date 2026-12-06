using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>A plugin installed on this server, as the plugin manager reports it.</summary>
/// <param name="Id">Plugin GUID.</param>
/// <param name="Name">Display name.</param>
/// <param name="Version">Installed version.</param>
/// <param name="TargetAbi">targetAbi from its meta.json, if it has one.</param>
/// <param name="Status">Status as shown to the admin (Active, Disabled, NotSupported...).</param>
/// <param name="IsEnabled">False when the admin has disabled it; a disabled plugin is never a blocker.</param>
/// <param name="IsBuiltIn">True for plugins shipped inside the server, which upgrade with it.</param>
/// <param name="HasManifestFile">False when it was installed without a meta.json: the server then writes one itself, with its own version as targetAbi and an empty timestamp.</param>
/// <param name="AutoUpdate">The plugin's auto-update setting; false means Jellyfin never updates it by itself.</param>
/// <param name="IsLoaded">True when the server loaded it and it is running now.</param>
public sealed record InstalledPlugin(
    Guid Id,
    string Name,
    string Version,
    string? TargetAbi,
    string Status,
    bool IsEnabled = true,
    bool IsBuiltIn = false,
    bool HasManifestFile = true,
    bool AutoUpdate = true,
    bool IsLoaded = true);

/// <summary>One release of a plugin, as listed in a repository manifest.</summary>
public sealed record PackageRelease(string Version, string? TargetAbi, string? Timestamp);

/// <summary>A plugin as listed in one repository manifest, with every release it lists.</summary>
public sealed record RepositoryPackage(Guid Id, string Name, string RepositoryName, IReadOnlyList<PackageRelease> Releases);
