using System;
using System.Collections.Generic;
using System.Globalization;
using Jellyfin.Plugin.UpgradePreflight.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.UpgradePreflight;

/// <summary>Plugin entry point. Holds settings and registers the dashboard page.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Initializes a new instance of the <see cref="Plugin"/> class.</summary>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets the running instance.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Upgrade Preflight";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("6d744501-06c0-4785-b469-f6bd4fb4781d");

    /// <inheritdoc />
    public override string Description =>
        "Before a Jellyfin upgrade, reports which installed plugins have a build for the target version. Read-only.";

    /// <inheritdoc />
    public override void OnUninstalling()
    {
        // Remove the cached report. Jellyfin keeps the settings file and task history itself.
        Reporting.ReportService.DeleteCacheFile();
        base.OnUninstalling();
    }

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}.Configuration.configPage.html",
                    GetType().Namespace)
            }
        };
    }
}
