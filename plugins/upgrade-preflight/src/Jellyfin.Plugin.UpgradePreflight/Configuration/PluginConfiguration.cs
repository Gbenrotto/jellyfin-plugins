using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.UpgradePreflight.Configuration;

/// <summary>Settings saved by Jellyfin in the plugin's XML config file.</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the version to check against: a line such as "13" (the newest 13.x)
    /// or an exact version such as "12.4". Empty means the next line after this server.
    /// </summary>
    public string TargetVersion { get; set; } = string.Empty;
}
