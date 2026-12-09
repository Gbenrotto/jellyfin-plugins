using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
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
/// (IInstallationManager.GetPackages) for the repositories the admin has configured, plus,
/// when the server reports a repository as empty, one more read of that same URL with the
/// server's own HTTP client, to tell an empty catalogue from one that could not be read.
/// We pass filterIncompatible: false so releases for newer lines are kept; the server's
/// normal catalogue view hides them.
///
/// The cached report always belongs to the saved target. A check for any other target is
/// returned but not cached, so the page, the weekly task and GET always agree. The cache is
/// rebuilt when the saved target, the server version, the installed plugins or the
/// repository list change.
/// </remarks>
public class ReportService
{
    /// <summary>The most of a reportedly empty manifest that is read to check it really is empty.</summary>
    private const int EmptyCheckLimit = 64 * 1024;

    /// <summary>How long one repository may take. Repositories are read in parallel.</summary>
    private static readonly TimeSpan RepositoryTimeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly IServerApplicationHost _appHost;
    private readonly IApplicationPaths _appPaths;
    private readonly IServerConfigurationManager _config;
    private readonly IPluginManager _pluginManager;
    private readonly IInstallationManager _installationManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ReportService> _logger;

    // Only one report is built at a time. Reads of the cached copy never wait for this.
    private readonly SemaphoreSlim _buildLock = new(1, 1);
    private volatile CachedReport? _cached;

    /// <summary>Initializes a new instance of the <see cref="ReportService"/> class.</summary>
    public ReportService(
        IServerApplicationHost appHost,
        IApplicationPaths appPaths,
        IServerConfigurationManager config,
        IPluginManager pluginManager,
        IInstallationManager installationManager,
        IHttpClientFactory httpClientFactory,
        ILogger<ReportService> logger)
    {
        _appHost = appHost;
        _appPaths = appPaths;
        _config = config;
        _pluginManager = pluginManager;
        _installationManager = installationManager;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    private static Plugin Self => Plugin.Instance
        ?? throw new InvalidOperationException("Upgrade Preflight is not initialised.");

    private static string CachePath => Path.Combine(Self.DataFolderPath, "last-report.json");

    /// <summary>
    /// The saved target, or the next line after this server when none is saved, or the saved
    /// one is invalid or no longer ahead of the server (for example after upgrading to it).
    /// </summary>
    public UpgradeTarget ConfiguredTarget()
    {
        var server = _appHost.ApplicationVersion;
        return UpgradeTarget.TryParse(Self.Configuration.TargetVersion, out var saved) && saved.ProblemFor(server) is null
            ? saved
            : UpgradeTarget.NextLineAfter(server);
    }

    /// <summary>Checks a target typed by the admin. Returns null if it is usable, otherwise why not.</summary>
    public string? CheckTarget(UpgradeTarget target) => target.ProblemFor(_appHost.ApplicationVersion);

    /// <summary>
    /// Returns the report for the saved target: the cached one if it is still valid,
    /// otherwise a fresh one.
    /// </summary>
    public async Task<PreflightReport> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var target = ConfiguredTarget();
        var key = CacheKey(target);

        var cached = _cached ?? (_cached = ReadCacheFile());
        if (cached is not null && cached.Key == key)
        {
            return cached.Report;
        }

        return await BuildAsync(target, cancellationToken, reuseIfCurrent: true).ConfigureAwait(false);
    }

    /// <summary>Builds a fresh report for a target. Caches it only when it is the saved target.</summary>
    /// <param name="target">The target.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="reuseIfCurrent">If another request built a valid report while this one waited, return that instead of building again.</param>
    public async Task<PreflightReport> BuildAsync(UpgradeTarget target, CancellationToken cancellationToken, bool reuseIfCurrent = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        await _buildLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (reuseIfCurrent && _cached is { } current && current.Key == CacheKey(target))
            {
                return current.Report;
            }

            var installed = _pluginManager.Plugins
                .Where(p => p.Id != Self.Id) // Do not report on ourselves.
                .Select(p => (Plugin: p, State: EffectiveState(p)))
                .Where(x => x.State.Status is not (PluginStatus.Deleted or PluginStatus.Superseded))
                .Select(x => new InstalledPlugin(
                    x.Plugin.Id,
                    x.Plugin.Name,
                    x.Plugin.Version.ToString(),
                    x.Plugin.Manifest.TargetAbi,
                    DescribeStatus(x.Plugin, x.State.Status),
                    IsEnabled: x.State.Status != PluginStatus.Disabled,
                    IsBuiltIn: IsBuiltIn(x.Plugin.Path),
                    HasManifestFile: x.Plugin.Manifest.Timestamp != default,
                    AutoUpdate: x.State.AutoUpdate,
                    IsLoaded: x.Plugin.IsEnabledAndSupported && x.Plugin.Instance is not null))
                .ToList();

            var (packages, unreachable) = await ReadRepositoriesAsync(cancellationToken).ConfigureAwait(false);

            var report = ReportBuilder.Build(
                _appHost.ApplicationVersion, target, installed, packages, unreachable, DateTime.UtcNow);

            if (target == ConfiguredTarget())
            {
                var entry = new CachedReport(CacheKey(target), report);
                _cached = entry;
                WriteCacheFile(entry);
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
            _buildLock.Release();
        }
    }

    /// <summary>Deletes the cached report. Called when the plugin is uninstalled.</summary>
    public static void DeleteCacheFile()
    {
        try
        {
            File.Delete(CachePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing useful to do; Jellyfin is removing the plugin anyway.
        }
    }

    /// <summary>
    /// Reads every enabled repository in parallel, each with its own time limit. A repository
    /// that fails for any reason (timeout, network, a manifest Jellyfin cannot parse) is listed
    /// as unreachable; it never stops the rest of the report. Results keep the configured
    /// repository order, which Jellyfin's updater also uses.
    /// </summary>
    private async Task<(List<RepositoryPackage> Packages, List<string> Unreachable)> ReadRepositoriesAsync(CancellationToken cancellationToken)
    {
        var repos = _config.Configuration.PluginRepositories.Where(r => r.Enabled).ToList();
        var reads = repos.Select(r => ReadOneAsync(r.Name, r.Url, cancellationToken)).ToList();
        var results = await Task.WhenAll(reads).ConfigureAwait(false);

        var packages = new List<RepositoryPackage>();
        var unreachable = new List<string>();
        foreach (var (name, listed) in results)
        {
            if (listed is null)
            {
                unreachable.Add(name);
            }
            else
            {
                packages.AddRange(listed);
            }
        }

        return (packages, unreachable);
    }

    private async Task<(string Name, List<RepositoryPackage>? Packages)> ReadOneAsync(string? repoName, string? url, CancellationToken cancellationToken)
    {
        var name = string.IsNullOrWhiteSpace(repoName) ? (url ?? "unnamed") : repoName;
        if (string.IsNullOrWhiteSpace(url))
        {
            return (name, null);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RepositoryTimeout);
        try
        {
            // GetPackages returns an empty array for some errors (404, bad JSON) and throws
            // for others (timeouts, null entries, bad version strings).
            var listed = await _installationManager.GetPackages(name, url, false, timeout.Token).ConfigureAwait(false);
            if (listed.Length == 0)
            {
                if (await IsEmptyManifestAsync(url, timeout.Token).ConfigureAwait(false))
                {
                    _logger.LogInformation("Upgrade Preflight: repository {Repository} ({Url}) lists no plugins", name, url);
                    return (name, new List<RepositoryPackage>());
                }

                // Jellyfin logs the cause itself; name the repository so the two can be matched.
                _logger.LogWarning("Upgrade Preflight: repository {Repository} ({Url}) returned no plugins (unreachable, not found or not a manifest)", name, url);
                return (name, null);
            }

            var packages = new List<RepositoryPackage>();
            foreach (var p in listed.Where(p => p?.Versions is not null))
            {
                var releases = p.Versions
                    .Where(v => v is not null)
                    .Select(v => new PackageRelease(v.Version, v.TargetAbi, v.Timestamp))
                    .ToList();
                packages.Add(new RepositoryPackage(p.Id, p.Name ?? string.Empty, name, releases));
            }

            return (name, packages);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Upgrade Preflight: could not read repository {Repository}", name);
            return (name, null);
        }
    }

    /// <summary>
    /// What a cached report depends on: target, server version, installed plugins (with their
    /// effective status and auto-update setting) and the repository list. If any of them
    /// changes, the cached report is rebuilt.
    /// </summary>
    private string CacheKey(UpgradeTarget target)
    {
        var plugins = _pluginManager.Plugins
            .Select(p => (Plugin: p, State: EffectiveState(p)))
            .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Plugin.Id:N}:{x.Plugin.Version}:{x.Plugin.Manifest.Status}:{x.State.Status}:{x.State.AutoUpdate}"))
            .OrderBy(s => s, StringComparer.Ordinal);
        var repos = _config.Configuration.PluginRepositories
            .Where(r => r.Enabled)
            .Select(r => r.Url ?? string.Empty);
        return string.Join('|', target.ToString(), _appHost.ApplicationVersion.ToString(), string.Join(';', plugins), string.Join(';', repos));
    }

    /// <summary>The plugin's status and auto-update setting after the next restart (see <see cref="PluginState"/>).</summary>
    private static (PluginStatus Status, bool AutoUpdate) EffectiveState(LocalPlugin p) =>
        PluginState.Effective(p.Manifest.Status, p.Manifest.AutoUpdate, () =>
        {
            try
            {
                return File.ReadAllText(Path.Combine(p.Path, "meta.json"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        });

    private static string DescribeStatus(LocalPlugin p, PluginStatus effective)
    {
        if (p.Manifest.Status == PluginStatus.Restart)
        {
            return effective + " (restart pending)";
        }

        // Manifest.Status can say Active for a plugin the server refused to load
        // (targetAbi newer than the server); IsEnabledAndSupported reflects what happened.
        if (p.Manifest.Status == PluginStatus.Active && !p.IsEnabledAndSupported)
        {
            return nameof(PluginStatus.NotSupported);
        }

        return p.Manifest.Status.ToString();
    }

    /// <summary>
    /// GetPackages returns nothing both for a manifest that is a valid empty list and for most
    /// errors. Reads the URL once more with the server's own HTTP client: only a successful
    /// response whose body is an empty JSON array (or null, which Jellyfin also accepts) counts.
    /// </summary>
    private async Task<bool> IsEmptyManifestAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _httpClientFactory.CreateClient(NamedClient.Default)
                .GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var buffer = new byte[EmptyCheckLimit + 1];
                var read = 0;
                int n;
                while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    read += n;
                }

                if (read > EmptyCheckLimit)
                {
                    return false;
                }

                using var doc = JsonDocument.Parse(buffer.AsMemory(0, read));
                return doc.RootElement.ValueKind == JsonValueKind.Null
                    || (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() == 0);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or UriFormatException or OperationCanceledException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Built-in plugins have no folder under the plugins directory: the server records them
    /// with the path of their DLL in its own install directory. Links in either path are
    /// resolved first, and the comparison ignores case on Windows, where paths do.
    /// </summary>
    private bool IsBuiltIn(string pluginPath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var pluginsRoot = Path.TrimEndingDirectorySeparator(Resolve(_appPaths.PluginsPath)) + Path.DirectorySeparatorChar;
        return !Path.TrimEndingDirectorySeparator(Resolve(pluginPath)).StartsWith(pluginsRoot, comparison);
    }

    /// <summary>The full path with any link in it resolved, walking up from the deepest folder that exists.</summary>
    private static string Resolve(string path)
    {
        var full = Path.GetFullPath(path);
        var rest = string.Empty;
        var current = full;
        while (!string.IsNullOrEmpty(current))
        {
            try
            {
                if (Directory.Exists(current) || File.Exists(current))
                {
                    var real = Directory.Exists(current)
                        ? new DirectoryInfo(current).ResolveLinkTarget(true)?.FullName ?? RealParent(current)
                        : new FileInfo(current).ResolveLinkTarget(true)?.FullName ?? RealParent(current);
                    return string.IsNullOrEmpty(rest) ? real : Path.Combine(real, rest);
                }
            }
            catch (IOException)
            {
                return full;
            }

            rest = string.IsNullOrEmpty(rest) ? Path.GetFileName(current) : Path.Combine(Path.GetFileName(current), rest);
            current = Path.GetDirectoryName(current);
        }

        return full;
    }

    /// <summary>The path with links in its parent folders resolved (the last part is not a link).</summary>
    private static string RealParent(string path)
    {
        var parent = Path.GetDirectoryName(path);
        return string.IsNullOrEmpty(parent) ? path : Path.Combine(Resolve(parent), Path.GetFileName(path));
    }

    private CachedReport? ReadCacheFile()
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                return null;
            }

            var entry = JsonSerializer.Deserialize<CachedReport>(File.ReadAllText(CachePath), JsonOptions);

            // Treat an old-format, incomplete or tampered file as missing.
            return entry is { Schema: CachedReport.CurrentSchema, Key: not null, Report.Plugins: not null } ? entry : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogInformation("Upgrade Preflight: ignoring unreadable or old cached report ({Error})", ex.Message);
            return null;
        }
    }

    private void WriteCacheFile(CachedReport entry)
    {
        // Write to a new, uniquely named file, then swap it in, so a reader never sees half a
        // file and nothing planted at a fixed temporary name is ever followed.
        var temp = Path.Combine(Self.DataFolderPath, "last-report." + Path.GetRandomFileName() + ".tmp");
        try
        {
            Directory.CreateDirectory(Self.DataFolderPath);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, entry, JsonOptions);
            }

            File.Move(temp, CachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The in-memory copy still serves requests; only the copy on disk is lost.
            _logger.LogWarning(ex, "Upgrade Preflight: could not save the report to disk");
            try
            {
                File.Delete(temp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(cleanup, "Upgrade Preflight: could not remove {Temp}", temp);
            }
        }
    }

    /// <summary>What is stored on disk: the report plus what it depends on.</summary>
    private sealed record CachedReport(string Key, PreflightReport Report)
    {
        public const int CurrentSchema = 3;

        public int Schema { get; init; } = CurrentSchema;
    }
}
