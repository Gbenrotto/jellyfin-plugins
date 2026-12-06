using System;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

public class CompatibilityRuleTests
{
    [Theory]
    // Same line, at or below the target: expected to load.
    [InlineData("12.0.0.0", "12.4", true)]
    [InlineData("12.4.0.0", "12.4", true)]
    [InlineData("10.11.0.0", "10.11.11", true)]
    [InlineData("13.0.0.0", "13", true)]
    // Newer than the target: the server itself refuses it.
    [InlineData("12.5.0.0", "12.4", false)]
    [InlineData("13.1.0.0", "13", false)]
    // Older line: passes the server's floor check but breaks on load.
    [InlineData("10.11.0.0", "12.4", false)]
    [InlineData("12.4.0.0", "13", false)]
    [InlineData("10.10.0.0", "10.11.11", false)]
    // Nothing usable: never claim compatibility.
    [InlineData(null, "12.4", false)]
    [InlineData("", "12.4", false)]
    [InlineData("not-a-version", "12.4", false)]
    public void IsCompatible(string? targetAbi, string target, bool expected)
    {
        Assert.True(VersionParsing.TryParse(target, out var t));
        Assert.Equal(expected, CompatibilityRule.IsCompatible(targetAbi, t));
    }

    [Theory]
    [InlineData("10.11.11.0", 10, 11, "10.11.x")]
    [InlineData("10.10.7.0", 10, 10, "10.10.x")]
    [InlineData("12.4.0.0", 12, 0, "12.x")]
    [InlineData("13.0.0.0", 13, 0, "13.x")]
    public void LineOf(string version, int major, int minor, string label)
    {
        var line = VersionLine.Of(Version.Parse(version));
        Assert.Equal(new VersionLine(major, minor), line);
        Assert.Equal(label, line.ToString());
    }

    [Theory]
    [InlineData("13", "13.0.0.0")]
    [InlineData("12.4", "12.4.0.0")]
    [InlineData(" v12.4.1 ", "12.4.1.0")]
    public void ParsingPadsToFourParts(string text, string expected)
    {
        Assert.True(VersionParsing.TryParse(text, out var v));
        Assert.Equal(Version.Parse(expected), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("twelve")]
    public void ParsingRejectsJunk(string? text)
    {
        Assert.False(VersionParsing.TryParse(text, out _));
    }
}
