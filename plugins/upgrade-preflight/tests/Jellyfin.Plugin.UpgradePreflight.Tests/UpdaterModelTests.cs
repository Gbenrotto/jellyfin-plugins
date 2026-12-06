using System;
using System.Linq;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using Jellyfin.Plugin.UpgradePreflight.Reporting;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

/// <summary>
/// Cases taken from a run of Jellyfin's real "Update Plugins" task (10.11.11 migrated to 12.4).
/// </summary>
public class UpdaterModelTests
{
    private static readonly UpgradeTarget Target124 = new(new VersionLine(12, 0), new Version(12, 4, 0, 0));

    private static InstalledPlugin P(string version = "1.0.0.0") => new(Guid.NewGuid(), "P", version, "10.11.0.0", "Active");

    private static PackageRelease[] R(params (string V, string? Abi)[] releases) => releases.Select(r => new PackageRelease(r.V, r.Abi, null)).ToArray();

    [Fact]
    public void SameVersionBothLinesFirstListedWins()
    {
        // Real case: 2.0 listed for 10.11 first, then for 12.0. Jellyfin installed the 10.11 build.
        var pick = UpdaterModel.WouldInstall(P(), R(("2.0.0.0", "10.11.0.0"), ("2.0.0.0", "12.0.0.0")), Target124);
        Assert.Equal("10.11.0.0", pick!.TargetAbi);

        pick = UpdaterModel.WouldInstall(P(), R(("2.0.0.0", "12.0.0.0"), ("2.0.0.0", "10.11.0.0")), Target124);
        Assert.Equal("12.0.0.0", pick!.TargetAbi);
    }

    [Fact]
    public void HigherOldLineVersionWins()
    {
        var pick = UpdaterModel.WouldInstall(P(), R(("2.0.0.0", "12.0.0.0"), ("2.1.0.0", "10.11.0.0")), Target124);
        Assert.Equal("2.1.0.0", pick!.Version);
    }

    [Fact]
    public void ReleasesNewerThanTargetAreIgnored()
    {
        var pick = UpdaterModel.WouldInstall(P(), R(("3.0.0.0", "12.5.0.0"), ("2.0.0.0", "12.0.0.0")), Target124);
        Assert.Equal("2.0.0.0", pick!.Version);
    }

    [Fact]
    public void EmptyTargetAbiIsOffered()
    {
        var pick = UpdaterModel.WouldInstall(P(), R(("3.0.0.0", ""), ("2.0.0.0", "12.0.0.0")), Target124);
        Assert.Equal("3.0.0.0", pick!.Version);
    }

    [Fact]
    public void NothingNewerMeansNothing()
    {
        Assert.Null(UpdaterModel.WouldInstall(P("1.0.0.0"), R(("1.0.0.0", "12.0.0.0")), Target124));
        Assert.Null(UpdaterModel.WouldInstall(P("3.0.1.0"), R(("3.0.0.0", "12.0.0.0")), Target124));
    }

    [Fact]
    public void DisabledAndAutoUpdateOffAreSkipped()
    {
        var releases = R(("2.0.0.0", "12.0.0.0"));
        Assert.Null(UpdaterModel.WouldInstall(P() with { IsEnabled = false }, releases, Target124));
        Assert.Null(UpdaterModel.WouldInstall(P() with { AutoUpdate = false }, releases, Target124));
    }
}
