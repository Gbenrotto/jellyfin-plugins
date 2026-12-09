using Jellyfin.Plugin.UpgradePreflight.Reporting;
using MediaBrowser.Model.Plugins;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

/// <summary>
/// Jellyfin keeps "Restart" and AutoUpdate=false in memory after a plugin is installed,
/// updated or disabled; the real values are on disk. Found on a live 10.11.11 server.
/// </summary>
public class PluginStateTests
{
    [Theory]
    [InlineData("{\"status\":\"Active\",\"autoUpdate\":true}", PluginStatus.Active, true)]
    [InlineData("{\"status\":\"Disabled\",\"autoUpdate\":true}", PluginStatus.Disabled, true)]
    [InlineData("{\"status\":\"Active\",\"autoUpdate\":false}", PluginStatus.Active, false)]
    [InlineData("{\"Status\":\"disabled\",\"AutoUpdate\":false}", PluginStatus.Disabled, false)]
    [InlineData("{\"status\":-1}", PluginStatus.Disabled, true)]
    [InlineData("{\"status\":\"Deleted\"}", PluginStatus.Deleted, true)]
    [InlineData("{\"status\":\"Restart\"}", PluginStatus.Active, true)]
    [InlineData("{\"status\":\"Nonsense\"}", PluginStatus.Active, true)]
    [InlineData("{\"status\":42}", PluginStatus.Active, true)]
    [InlineData("{\"name\":\"x\"}", PluginStatus.Active, true)]
    [InlineData("not json", PluginStatus.Active, true)]
    [InlineData("[1,2]", PluginStatus.Active, true)]
    public void ParsesMetaJson(string json, PluginStatus status, bool autoUpdate)
        => Assert.Equal((status, autoUpdate), PluginState.Parse(json));

    [Fact]
    public void JustDisabledPluginIsDisabled()
        => Assert.Equal(
            (PluginStatus.Disabled, true),
            PluginState.Effective(PluginStatus.Restart, false, () => "{\"status\":\"Disabled\",\"autoUpdate\":true}"));

    [Fact]
    public void JustUpdatedPluginKeepsItsAutoUpdateSetting()
        => Assert.Equal(
            (PluginStatus.Active, true),
            PluginState.Effective(PluginStatus.Restart, false, () => "{\"status\":\"Active\",\"autoUpdate\":true}"));

    [Fact]
    public void UnreadableMetaFallsBackToDefaults()
        => Assert.Equal((PluginStatus.Active, true), PluginState.Effective(PluginStatus.Restart, false, () => null));

    [Fact]
    public void OtherStatesUseMemoryAndNeverTouchDisk()
        => Assert.Equal(
            (PluginStatus.Disabled, false),
            PluginState.Effective(PluginStatus.Disabled, false, () => throw new System.InvalidOperationException("must not read")));
}
