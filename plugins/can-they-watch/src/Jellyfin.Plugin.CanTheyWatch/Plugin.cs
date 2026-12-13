using System;
using System.Collections.Generic;
using System.Globalization;
using Jellyfin.Plugin.CanTheyWatch.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.CanTheyWatch;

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
    public override string Name => "Can They Watch";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("b4acbdd8-6131-412e-b185-c3453cd40d8c");

    /// <inheritdoc />
    public override string Description =>
        "Checks whether one user can watch a playlist, collection or series start to finish, and says why not. Read-only.";

    /// <inheritdoc />
    public override void OnUninstalling()
    {
        Reporting.ReportStore.DeleteFile(DataFolderPath);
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
