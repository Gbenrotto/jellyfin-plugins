using System;
using System.Linq;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using Jellyfin.Plugin.UpgradePreflight.Reporting;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

/// <summary>Fixes for review findings UP-09, UP-10 and UP-11 (0.4.0).</summary>
public class ReviewFixTests
{
    private static readonly Version Server1011 = new(10, 11, 11, 0);
    private static readonly DateTime Now = new(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);

    private static UpgradeTarget T(string text)
    {
        Assert.True(UpgradeTarget.TryParse(text, out var t));
        return t;
    }

    private static PackageRelease[] R(params (string V, string? Abi)[] releases) => releases.Select(r => new PackageRelease(r.V, r.Abi, null)).ToArray();

    // UP-09: "12.4.x" means the newest 12.4 patch, not 12.4.0.
    [Theory]
    [InlineData("12.4.x", "12.4.x")]
    [InlineData("12.4.X", "12.4.x")]
    [InlineData("10.11.6.x", "10.11.6.x")]
    [InlineData("12.4.1.x", "12.4.1.x")]
    public void PatchWildcardRoundTrips(string text, string shown) => Assert.Equal(shown, T(text).ToString());

    [Theory]
    [InlineData("12.4.x", "12.4.3.0", true)]
    [InlineData("12.4.x", "12.4.0.0", true)]
    [InlineData("12.4.x", "12.5.0.0", false)]
    [InlineData("12.4", "12.4.3.0", false)]
    [InlineData("10.11.x", "10.11.20.0", true)]
    public void PatchWildcardAcceptsLaterPatches(string target, string abi, bool accepted) =>
        Assert.Equal(accepted, T(target).Accepts(Version.Parse(abi)));

    [Fact]
    public void PatchWildcardOnTheServersOwnVersionIsAllowed()
    {
        // On 12.4.2, "12.4.x" means "a later 12.4 patch", which may exist; "12.4" does not.
        var server = new Version(12, 4, 2, 0);
        Assert.Null(T("12.4.x").ProblemFor(server));
        Assert.NotNull(T("12.4").ProblemFor(server));
        Assert.NotNull(T("12.3.x").ProblemFor(server));
    }

    [Fact]
    public void FourPartVersionWithXIsExact() => Assert.Equal(0, T("12.4.1.2.x").OpenFrom);

    // UP-10: Jellyfin compares versions as written, so "1.2.0.0" is newer than an installed "1.2".
    [Fact]
    public void UpdaterComparesVersionsUnpadded()
    {
        var plugin = new InstalledPlugin(Guid.NewGuid(), "P", "1.2", "10.11.0.0", "Active");
        var pick = UpdaterModel.WouldInstall(plugin, R(("1.2.0.0", "12.0.0.0")), T("12.4"));
        Assert.Equal("1.2.0.0", pick!.Version);

        plugin = plugin with { Version = "1.2.0.0" };
        Assert.Null(UpdaterModel.WouldInstall(plugin, R(("1.2", "12.0.0.0")), T("12.4")));
    }

    [Fact]
    public void UpdaterSortsUnpaddedLongerVersionFirst()
    {
        // "1.2.0" sorts above "1.2" in System.Version, whatever the listing order.
        var plugin = new InstalledPlugin(Guid.NewGuid(), "P", "1.0.0.0", "10.11.0.0", "Active");
        var pick = UpdaterModel.WouldInstall(plugin, R(("1.2", "10.11.0.0"), ("1.2.0", "12.0.0.0")), T("12.4"));
        Assert.Equal("12.0.0.0", pick!.TargetAbi);
    }

    // UP-11: already on a build for the target, auto-update off, newer build listed: Ready, with a note.
    [Fact]
    public void InstalledBuildForTargetWithAutoUpdateOffIsReady()
    {
        var id = Guid.NewGuid();
        var plugin = new InstalledPlugin(id, "Hotel", "2.0.0.0", "12.0.0.0", "Active", AutoUpdate: false);
        var package = new RepositoryPackage(id, "Hotel", "Repo1", R(("2.0.0.0", "12.0.0.0"), ("2.1.0.0", "12.0.0.0")).ToList());
        var report = ReportBuilder.Build(Server1011, T("12.4"), new[] { plugin }, new[] { package }, Array.Empty<string>(), Now);

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.Ready, r.Verdict);
        Assert.False(r.IsBlocker);
        Assert.Contains("auto-update is off", r.Reason, StringComparison.Ordinal);
        Assert.Equal("2.1.0.0", r.CompatibleVersion);
    }

    [Fact]
    public void InstalledBuildForTargetStillManualWhenUpdaterWouldPickOldLine()
    {
        // The updater would replace a good build with a higher-numbered 10.11 one: keep warning.
        var id = Guid.NewGuid();
        var plugin = new InstalledPlugin(id, "India", "2.0.0.0", "12.0.0.0", "Active");
        var package = new RepositoryPackage(id, "India", "Repo1", R(("2.0.0.0", "12.0.0.0"), ("2.1.0.0", "12.0.0.0"), ("2.2.0.0", "10.11.0.0")).ToList());
        var report = ReportBuilder.Build(Server1011, T("12.4"), new[] { plugin }, new[] { package }, Array.Empty<string>(), Now);

        Assert.Equal(Verdict.ManualInstall, Assert.Single(report.Plugins).Verdict);
    }
}
