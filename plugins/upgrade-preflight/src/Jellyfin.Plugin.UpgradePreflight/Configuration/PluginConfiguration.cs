using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.UpgradePreflight.Configuration;

/// <summary>Settings saved by Jellyfin in the plugin's XML config file.</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the version to check against, e.g. "12.4" or "13".
    /// Empty means "the next major line after this server".
    /// </summary>
    public string TargetVersion { get; set; } = string.Empty;
}
