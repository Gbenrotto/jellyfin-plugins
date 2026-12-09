using System;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

public class CompatibilityRuleTests
{
    private static UpgradeTarget T(string text)
    {
        Assert.True(UpgradeTarget.TryParse(text, out var t));
        return t;
    }

    [Theory]
    // Exact target: same line and no newer than the target.
    [InlineData("12.0.0.0", "12.4", true)]
    [InlineData("12.4.0.0", "12.4", true)]
    [InlineData("12.0", "12.4", true)]          // two-part targetAbi, as real manifests use
    [InlineData("10.11.11", "10.11.11", true)]  // three-part
    [InlineData("12.5.0.0", "12.4", false)]     // newer than target: the server refuses it
    [InlineData("12.4.0.0", "12.2", false)]
    [InlineData("10.11.0.0", "12.4", false)]    // older line: declared for something else
    [InlineData("10.10.0.0", "10.11.11", false)]
    // Whole-line target: anything declared for the line counts.
    [InlineData("12.4.0.0", "12", true)]
    [InlineData("13.0.0.0", "13", true)]
    [InlineData("13.2.0.0", "13.x", true)]
    [InlineData("12.4.0.0", "13", false)]
    [InlineData("10.11.0.0", "10.11", true)]
    // Nothing usable: never claim a line. "12" and "v12.0" are unparseable to Jellyfin too.
    [InlineData(null, "12.4", false)]
    [InlineData("", "12.4", false)]
    [InlineData("12", "12", false)]
    [InlineData("v12.0", "12", false)]
    [InlineData("12.5.0.0", "12", true)]       // whole line: any 12.x release counts
    [InlineData("not-a-version", "12.4", false)]
    public void IsBuiltFor(string? targetAbi, string target, bool expected)
    {
        Assert.Equal(expected, CompatibilityRule.IsBuiltFor(targetAbi, T(target)));
    }

    [Theory]
    [InlineData(null, true)]            // empty targetAbi: the server offers it everywhere
    [InlineData("", true)]
    [InlineData("10.11.0.0", true)]     // older line: no ceiling in the server's filter
    [InlineData("12.4.0.0", true)]
    [InlineData("12.5.0.0", false)]
    public void ServerWouldOfferOn124(string? targetAbi, bool expected)
    {
        Assert.Equal(expected, CompatibilityRule.ServerWouldOffer(targetAbi, T("12.4")));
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
    [InlineData("13", true, "13.x")]
    [InlineData("13.x", true, "13.x")]
    [InlineData("v12", true, "12.x")]
    [InlineData("V12.4", false, "12.4")]
    [InlineData("10.11", true, "10.11.x")]
    [InlineData("12.4", false, "12.4")]
    [InlineData(" 12.4.1 ", false, "12.4.1")]
    [InlineData("10.11.11", false, "10.11.11")]
    public void TargetParsing(string text, bool wholeLine, string shown)
    {
        var t = T(text);
        Assert.Equal(wholeLine, t.IsWholeLine);
        Assert.Equal(shown, t.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("twelve")]
    [InlineData("12.4.1.2.3")]
    [InlineData("99999999999")]
    [InlineData("11")]
    [InlineData("10")]
    [InlineData("9.0")]
    [InlineData("-12")]
    [InlineData("12.-1")]
    [InlineData("../../etc")]
    [InlineData("10.12")]
    [InlineData("10.99.1")]
    [InlineData("vv12")]
    public void TargetParsingRejectsJunk(string? text)
    {
        Assert.False(UpgradeTarget.TryParse(text, out _));
    }

    [Theory]
    [InlineData("10.11.11.0", "12.x")]
    [InlineData("10.10.7.0", "10.11.x")]
    [InlineData("12.4.0.0", "13.x")]
    public void NextLine(string server, string expected)
    {
        Assert.Equal(expected, UpgradeTarget.NextLineAfter(Version.Parse(server)).ToString());
    }

    [Theory]
    [InlineData("13", "12.4.0.0", null)]
    [InlineData("12", "12.1.0.0", null)]          // same line as a whole: newest patch
    [InlineData("12.4", "12.1.0.0", null)]
    [InlineData("12.4", "12.4.0.0", "already")]
    [InlineData("12.1", "12.4.0.0", "already")]
    [InlineData("10.11", "12.4.0.0", "older")]
    [InlineData("12", "10.11.11.0", null)]
    public void TargetProblems(string target, string server, string? expected)
    {
        var problem = T(target).ProblemFor(Version.Parse(server));
        if (expected is null)
        {
            Assert.Null(problem);
        }
        else
        {
            Assert.Contains(expected, problem, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("12.0.0.0", false)]
    [InlineData("12.0", false)]
    [InlineData("12", true)]
    [InlineData("v12.0", true)]
    [InlineData("abc", true)]
    public void BreaksUpdater(string? abi, bool expected)
    {
        Assert.Equal(expected, CompatibilityRule.BreaksUpdater(abi));
    }
}
