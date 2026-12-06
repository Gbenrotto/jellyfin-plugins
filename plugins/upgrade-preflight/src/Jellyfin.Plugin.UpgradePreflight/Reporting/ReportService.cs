using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Common.Updates;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>
/// Gathers data from the server, builds the report and caches it on disk.
/// </summary>
/// <remarks>
/// Reads only. The only network traffic is the server's own manifest download
/// (IInstallationManager.GetPackages) for the repositories the admin has configured.
/// We pass filterIncompatible: false so releases for newer lines are kept; the server's
/// normal catalogue view hides them.
/// </remarks>
public class ReportService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IServerApplicationHost _appHost;
    private readonly IApplicationPaths _appPaths;
    private readonly IServerConfigurationManager _config;
    private readonly IPluginManager _pluginManager;
    private readonly IInstallationManager _installationManager;
    private readonly ILogger<ReportService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Initializes a new instance of the <see cref="ReportService"/> class.</summary>
    public ReportService(
        IServerApplicationHost appHost,
        IApplicationPaths appPaths,
        IServerConfigurationManager config,
        IPluginManager pluginManager,
        IInstallationManager installationManager,
        ILogger<ReportService> logger)
    {
        _appHost = appHost;
        _appPaths = appPaths;
        _config = config;
        _pluginManager = pluginManager;
        _installationManager = installationManager;
        _logger = logger;
    }

    /// <summary>
    /// Built-in plugins have no folder under the plugins directory: the server records them
    /// with the path of their DLL in its own install directory.
    /// </summary>
    private bool IsBuiltIn(string pluginPath)
    {
        var pluginsRoot = Path.GetFullPath(_appPaths.PluginsPath) + Path.DirectorySeparatorChar;
        return !Path.GetFullPath(pluginPath).StartsWith(pluginsRoot, StringComparison.Ordinal);
    }

    private static string CachePath =>
        Path.Combine(Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), "last-report.json");

    /// <summary>Works out the target: the given text, else the saved setting, else the next major line.</summary>
    public Version ResolveTarget(string? requested)
    {
        if (VersionParsing.TryParse(requested, out var fromRequest))
        {
            return fromRequest;
        }

        if (VersionParsing.TryParse(Plugin.Instance?.Configuration.TargetVersion, out var fromConfig))
        {
            return fromConfig;
        }

        var current = VersionLine.Of(_appHost.ApplicationVersion);
        // 10.11 is followed by 12 (there was no 11); otherwise the next major.
        var nextMajor = current.Major <= 10 ? 12 : current.Major + 1;
        return new Version(nextMajor, 0, 0, 0);
    }

    /// <summary>Builds a fresh report and caches it.</summary>
    public async Task<PreflightReport> RefreshAsync(Version target, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var installed = _pluginManager.Plugins
                .Select(p => new InstalledPlugin(
                    p.Id,
                    p.Name,
                    p.Version.ToString(),
                    p.Manifest.TargetAbi,
                    p.Manifest.Status.ToString(),
                    IsBuiltIn(p.Path)))
                .ToList();

            var packages = new List<RepositoryPackage>();
            var unreachable = new List<string>();
            foreach (var repo in _config.Configuration.PluginRepositories.Where(r => r.Enabled))
            {
                var name = repo.Name ?? repo.Url ?? "unnamed";
                if (string.IsNullOrWhiteSpace(repo.Url))
                {
                    unreachable.Add(name);
                    continue;
                }

                // GetPackages logs and returns an empty array on network or parse errors.
                var listed = await _installationManager
                    .GetPackages(name, repo.Url, false, cancellationToken)
                    .ConfigureAwait(false);
                if (listed.Length == 0)
                {
                    unreachable.Add(name);
                    continue;
                }

                packages.AddRange(listed
                    .Select(p => new RepositoryPackage(
                        p.Id,
                        p.Name,
                        name,
                        p.Versions.Select(v => new PackageRelease(v.Version, v.TargetAbi, v.Timestamp)).ToList())));
            }

            var report = ReportBuilder.Build(
                _appHost.ApplicationVersion, target, installed, packages, unreachable, DateTime.UtcNow);

            // Jellyfin does not create a plugin's data folder until something writes to it.
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            await File.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(report, JsonOptions), cancellationToken)
                .ConfigureAwait(false);
            _logger.LogInformation(
                "Upgrade Preflight: target {Target}, {Blockers} blocking plugin(s) of {Total}",
                report.TargetVersion,
                report.BlockerCount,
                report.Plugins.Count);
            return report;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Returns the cached report, or null if none has been built.</summary>
    public async Task<PreflightReport?> GetCachedAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(CachePath))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(CachePath);
            return await JsonSerializer.DeserializeAsync<PreflightReport>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Upgrade Preflight: cached report unreadable; it will be rebuilt");
            return null;
        }
    }
}
