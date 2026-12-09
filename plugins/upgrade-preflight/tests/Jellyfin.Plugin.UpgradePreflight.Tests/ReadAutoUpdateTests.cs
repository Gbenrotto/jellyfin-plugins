using Jellyfin.Plugin.UpgradePreflight.Reporting;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

public class ReadAutoUpdateTests
{
    [Theory]
    [InlineData("{\"autoUpdate\": true}", true)]
    [InlineData("{\"autoUpdate\": false}", false)]
    [InlineData("{\"AutoUpdate\": false}", false)]
    [InlineData("{\"name\": \"x\"}", true)]
    [InlineData("not json", true)]
    [InlineData("[1,2]", true)]
    public void ReadsAutoUpdateFromMetaJson(string json, bool expected)
        => Assert.Equal(expected, ReportService.ReadAutoUpdate(json));
}
