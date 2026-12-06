using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>A plugin installed on this server, as the plugin manager reports it.</summary>
/// <remarks>IsBuiltIn is true for plugins shipped inside the server (TMDb, OMDb and so on), which upgrade with it.</remarks>
public sealed record InstalledPlugin(Guid Id, string Name, string Version, string? TargetAbi, string Status, bool IsBuiltIn = false);

/// <summary>One release of a plugin, as listed in a repository manifest.</summary>
public sealed record PackageRelease(string Version, string? TargetAbi, string? Timestamp);

/// <summary>A plugin as listed in one repository manifest, with every release it lists.</summary>
public sealed record RepositoryPackage(Guid Id, string Name, string RepositoryName, IReadOnlyList<PackageRelease> Releases);
