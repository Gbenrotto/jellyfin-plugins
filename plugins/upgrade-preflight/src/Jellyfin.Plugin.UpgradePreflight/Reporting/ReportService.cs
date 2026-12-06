using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Common.Updates;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>
/// Gathers data from the server, builds the report and caches it.
/// </summary>
/// <remarks>
/// Reads only. The only network traffic is the server's own manifest download
/// (IInstallationManager.GetPackages) for the repositories the admin has configured.
/// We pass filterIncompatible: false so releases for newer lines are kept; the server's
/// normal catalogue view hides them.
///
/// The cached report always belongs to the saved target setting. A check for any other
/// target is returned but not cached, so the page, the weekly task and GET always agree.
/// </remarks>
public class ReportService
{
    /// <summary>How long one repository may take before it is reported as unreachable.</summary>
    private static readonly TimeSpan RepositoryTimeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IServerApplicationHost _appHost;
    private readonly IApplicationPaths _appPaths;
    private readonly IServerConfigurationManager _config;
    private readonly IPluginManager _pluginManager;
    private readonly IInstallationManager _installationManager;
    private readonly ILogger<ReportService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private PreflightReport? _cached;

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

    private static Plugin Self => Plugin.Instance
        ?? throw new InvalidOperationException("Upgrade Preflight is not initialised.");

    private static string CachePath => Path.Combine(Self.DataFolderPath, "last-report.json");

    /// <summary>The saved target, or the next line after this server when none is saved (or it is invalid).</summary>
    public UpgradeTarget ConfiguredTarget()
    {
        return UpgradeTarget.TryParse(Self.Configuration.TargetVersion, out var saved)
            ? saved
            : UpgradeTarget.NextLineAfter(_appHost.ApplicationVersion);
    }

    /// <summary>
    /// Returns the report for the saved target: the cached one if it still matches the saved
    /// target and this server's version, otherwise a fresh one.
    /// </summary>
    public async Task<PreflightReport> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var target = ConfiguredTarget();
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _cached ??= ReadCacheFile();
            if (_cached is not null
                && _cached.Target == target.ToString()
                && _cached.ServerVersion == _appHost.ApplicationVersion.ToString()
                && _cached.PluginsFingerprint == Fingerprint())
            {
                return _cached;
            }
        }
        finally
        {
            _lock.Release();
        }

        return await BuildAsync(target, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds a fresh report for a target. Caches it only when it is the saved target.</summary>
    public async Task<PreflightReport> BuildAsync(UpgradeTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var installed = _pluginManager.Plugins
                .Where(p => p.Id != Self.Id) // Do not report on ourselves.
                .Where(p => p.Manifest.Status is not (PluginStatus.Deleted or PluginStatus.Superseded))
                .Select(p => new InstalledPlugin(
                    p.Id,
                    p.Name,
                    p.Version.ToString(),
                    p.Manifest.TargetAbi,
                    DescribeStatus(p),
                    IsEnabled: p.Manifest.Status != PluginStatus.Disabled,
                    IsBuiltIn: IsBuiltIn(p.Path),
                    HasManifestFile: p.Manifest.Timestamp != default,
                    AutoUpdate: p.Manifest.AutoUpdate))
                .ToList();

            var (packages, unreachable) = await ReadRepositoriesAsync(cancellationToken).ConfigureAwait(false);

            var report = ReportBuilder.Build(
                _appHost.ApplicationVersion, target, installed, packages, unreachable, DateTime.UtcNow)
                with { PluginsFingerprint = Fingerprint() };

            if (target == ConfiguredTarget())
            {
                _cached = report;
                WriteCacheFile(report);
            }

            _logger.LogInformation(
                "Upgrade Preflight: target {Target}, {Blockers} blocking plugin(s) of {Total}, {Unreachable} unreadable repositories",
                report.Target,
                report.BlockerCount,
                report.Plugins.Count,
                unreachable.Count);
            return report;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Reads every enabled repository. A repository that fails for any reason (timeout,
    /// network, a manifest Jellyfin cannot parse) is listed as unreachable; it never stops
    /// the rest of the report.
    /// </summary>
    private async Task<(List<RepositoryPackage> Packages, List<string> Unreachable)> ReadRepositoriesAsync(CancellationToken cancellationToken)
    {
        var packages = new List<RepositoryPackage>();
        var unreachable = new List<string>();

        foreach (var repo in _config.Configuration.PluginRepositories.Where(r => r.Enabled))
        {
            var name = string.IsNullOrWhiteSpace(repo.Name) ? (repo.Url ?? "unnamed") : repo.Name;
            if (string.IsNullOrWhiteSpace(repo.Url))
            {
                unreachable.Add(name);
                continue;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RepositoryTimeout);
            try
            {
                // GetPackages returns an empty array for some errors (404, bad JSON) and throws
                // for others (timeouts, null entries, bad version strings).
                var listed = await _installationManager.GetPackages(name, repo.Url, false, timeout.Token).ConfigureAwait(false);
                if (listed.Length == 0)
                {
                    unreachable.Add(name);
                    continue;
                }

                foreach (var p in listed.Where(p => p?.Versions is not null))
                {
                    packages.Add(new RepositoryPackage(
                        p.Id,
                        p.Name ?? string.Empty,
                        name,
                        p.Versions.Where(v => v is not null).Select(v => new PackageRelease(v.Version, v.TargetAbi, v.Timestamp)).ToList()));
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Upgrade Preflight: could not read repository {Repository}", name);
                unreachable.Add(name);
            }
        }

        return (packages, unreachable);
    }

    /// <summary>Identifies the installed plugin set, so a cached report is rebuilt when plugins change.</summary>
    private string Fingerprint() => string.Join(
        ';',
        _pluginManager.Plugins
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Id:N}:{p.Version}:{p.Manifest.Status}"))
            .OrderBy(s => s, StringComparer.Ordinal));

    private static string DescribeStatus(LocalPlugin p)
    {
        // Manifest.Status can say Active for a plugin the server refused to load
        // (targetAbi newer than the server); IsEnabledAndSupported reflects what happened.
        if (p.Manifest.Status == PluginStatus.Active && !p.IsEnabledAndSupported)
        {
            return nameof(PluginStatus.NotSupported);
        }

        return p.Manifest.Status.ToString();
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

    private PreflightReport? ReadCacheFile()
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                return null;
            }

            var report = JsonSerializer.Deserialize<PreflightReport>(File.ReadAllText(CachePath), JsonOptions);

            // Treat an incomplete or tampered file as missing.
            return report?.Plugins is null || report.Target is null || report.ServerVersion is null ? null : report;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Upgrade Preflight: cached report unreadable; it will be rebuilt");
            return null;
        }
    }

    private void WriteCacheFile(PreflightReport report)
    {
        try
        {
            // Write to a temporary file, then swap it in, so a reader never sees half a file.
            Directory.CreateDirectory(Self.DataFolderPath);
            var temp = CachePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(report, JsonOptions));
            File.Move(temp, CachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The in-memory copy still serves requests; only the copy on disk is lost.
            _logger.LogWarning(ex, "Upgrade Preflight: could not save the report to disk");
        }
    }
}
