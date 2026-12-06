using System;
using System.Linq;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
using Jellyfin.Plugin.UpgradePreflight.Reporting;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

public class ReportBuilderTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();
    private static readonly Version Server = new(10, 11, 11, 0);
    private static readonly DateTime Now = new(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc);

    private static UpgradeTarget T(string text)
    {
        Assert.True(UpgradeTarget.TryParse(text, out var t));
        return t;
    }

    private static InstalledPlugin Installed(Guid id, string name, string version = "1.0.0.0", string abi = "10.11.0.0")
        => new(id, name, version, abi, "Active");

    private static PreflightReport Run(string target, InstalledPlugin[] installed, params RepositoryPackage[] packages)
        => ReportBuilder.Build(Server, T(target), installed, packages, Array.Empty<string>(), Now);

    private static RepositoryPackage Pkg(Guid id, params (string Version, string? Abi)[] releases)
        => new(id, "P", "Repo1", releases.Select(r => new PackageRelease(r.Version, r.Abi, null)).ToList());

    [Fact]
    public void ReadyWhenTheUpdaterWillPickABuildForTheTargetLine()
    {
        var report = Run("12.4", new[] { Installed(A, "Alpha") }, Pkg(A, ("1.0.0.0", "10.11.0.0"), ("2.0.0.0", "12.0.0.0"), ("3.0.0.0", "13.0.0.0")));

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.Ready, r.Verdict);
        Assert.Equal("2.0.0.0", r.CompatibleVersion); // not the 13 build
        Assert.Equal("3.0.0.0", r.NewestVersion);
        Assert.True(report.SafeToUpgrade);
        Assert.Equal("12.x", report.TargetLine);
    }

    [Fact]
    public void SameVersionNumberOnBothLinesNeedsAManualInstall()
    {
        // Real Streamyfin shape: 0.70.1.0 published once per line.
        var report = Run("12.4", new[] { Installed(A, "Streamyfin", "0.70.1.0") }, Pkg(A, ("0.70.1.0", "10.11.0.0"), ("0.70.1.0", "12.0.0.0")));

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.ManualInstall, r.Verdict);
        Assert.False(r.IsBlocker);
        Assert.Contains("not newer than the installed version", r.Reason, StringComparison.Ordinal);
        Assert.Equal(1, report.ManualInstallCount);
        Assert.Equal("12.0.0.0", r.NewestTargetAbi); // tie broken by highest targetAbi
    }

    [Fact]
    public void InstalledOldLineBuildNewerThanCompatibleNeedsAManualInstall()
    {
        var report = Run("12.4", new[] { Installed(A, "Delta", "3.0.1.0") }, Pkg(A, ("3.0.1.0", "10.11.0.0"), ("3.0.0.0", "12.0.0.0")));
        Assert.Equal(Verdict.ManualInstall, Assert.Single(report.Plugins).Verdict);
    }

    [Fact]
    public void UpdaterPickingAnOldLineBuildNeedsAManualInstall()
    {
        // A later 10.11 release has a higher number than the 12.x one; Jellyfin's updater has no line check.
        var report = Run("12.4", new[] { Installed(A, "Echo", "1.0.0.0") }, Pkg(A, ("2.0.0.0", "12.0.0.0"), ("2.1.0.0", "10.11.0.0")));

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.ManualInstall, r.Verdict);
        Assert.Contains("would pick 2.1.0.0", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void AutoUpdateOffNeedsAManualInstall()
    {
        var plugin = Installed(A, "Foxtrot") with { AutoUpdate = false };
        var report = Run("12.4", new[] { plugin }, Pkg(A, ("2.0.0.0", "12.0.0.0")));
        Assert.Contains("auto-update is off", Assert.Single(report.Plugins).Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void WholeLineTargetAcceptsBuildsDeclaringALaterMinor()
    {
        var pkg = Pkg(A, ("2.0.0.0", "12.4.0.0"));
        Assert.Equal(Verdict.Ready, Assert.Single(Run("12", new[] { Installed(A, "Alpha") }, pkg).Plugins).Verdict);
        Assert.Equal(Verdict.NotYet, Assert.Single(Run("12.2", new[] { Installed(A, "Alpha") }, pkg).Plugins).Verdict);
    }

    [Fact]
    public void NotYetWhenOnlyOldLineBuildsExistAndItDoesNotClaimBreakage()
    {
        var report = Run("12.4", new[] { Installed(B, "Beta") }, Pkg(B, ("1.4.0.0", "10.11.0.0")));

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.NotYet, r.Verdict);
        Assert.True(r.IsBlocker);
        Assert.Contains("may still load", r.Reason, StringComparison.Ordinal);
        Assert.False(report.SafeToUpgrade);
        Assert.Equal(1, report.BlockerCount);
    }

    [Fact]
    public void EmptyTargetAbiIsShownAsNothingStated()
    {
        var r = Assert.Single(Run("12.4", new[] { Installed(B, "Beta") }, Pkg(B, ("1.0.0.0", ""))).Plugins);
        Assert.Equal(Verdict.NotYet, r.Verdict);
        Assert.Contains("declared for nothing stated", r.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("()", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownWhenNoRepositoryListsThePlugin()
    {
        var r = Assert.Single(Run("12.4", new[] { Installed(C, "Hand installed") }).Plugins);
        Assert.Equal(Verdict.Unknown, r.Verdict);
        Assert.Contains("declares 10.11.x, not 12.x", r.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("almost certainly", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownWithoutMetaJsonDoesNotInventATarget()
    {
        var plugin = Installed(C, "No meta") with { HasManifestFile = false };
        var r = Assert.Single(Run("12.4", new[] { plugin }).Plugins);
        Assert.Contains("without a meta.json", r.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("declares", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownMentionsUnreadableRepositories()
    {
        var report = ReportBuilder.Build(Server, T("12.4"), new[] { Installed(C, "X") }, Array.Empty<RepositoryPackage>(), new[] { "Broken" }, Now);
        var r = Assert.Single(report.Plugins);
        Assert.Contains("1 could not be read", r.Reason, StringComparison.Ordinal);
        Assert.Equal(new[] { "Broken" }, report.UnreachableRepositories);
    }

    [Fact]
    public void DisabledPluginsAreNotBlockers()
    {
        var plugin = Installed(B, "Gamma") with { IsEnabled = false, Status = "Disabled" };
        var report = Run("12.4", new[] { plugin }, Pkg(B, ("1.0.0.0", "10.11.0.0")));
        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.NotYet, r.Verdict);
        Assert.False(r.IsBlocker);
        Assert.True(report.SafeToUpgrade);
    }

    [Fact]
    public void BuiltInPluginsAreNeverBlockers()
    {
        var tmdb = new InstalledPlugin(Guid.NewGuid(), "TMDb", "10.11.11.0", null, "Active", IsBuiltIn: true);
        var report = Run("12.4", new[] { tmdb });
        Assert.Equal(Verdict.BuiltIn, Assert.Single(report.Plugins).Verdict);
        Assert.True(report.SafeToUpgrade);
    }

    [Fact]
    public void ListingsFromSeveralRepositoriesAreMerged()
    {
        var old = new RepositoryPackage(A, "Alpha", "Repo1", new[] { new PackageRelease("1.0.0.0", "10.11.0.0", null) });
        var updated = new RepositoryPackage(A, "Alpha", "Repo2", new[] { new PackageRelease("2.0.0.0", "12.0.0.0", null) });

        var r = Assert.Single(Run("12.4", new[] { Installed(A, "Alpha") }, old, updated).Plugins);
        Assert.Equal(Verdict.Ready, r.Verdict);
        Assert.Equal(new[] { "Repo1", "Repo2" }, r.Repositories.ToArray());
    }

    [Fact]
    public void RepositoryOrderDoesNotChangeTheResult()
    {
        var r1 = new RepositoryPackage(A, "D", "R1", new[] { new PackageRelease("5.0.0.0", "10.11.0.0", null) });
        var r2 = new RepositoryPackage(A, "D", "R2", new[] { new PackageRelease("5.0.0.0", "12.0.0.0", null) });
        var x = Assert.Single(Run("12.4", new[] { Installed(A, "D") }, r1, r2).Plugins);
        var y = Assert.Single(Run("12.4", new[] { Installed(A, "D") }, r2, r1).Plugins);
        Assert.Equal(x, y with { Repositories = x.Repositories });
        Assert.Equal(x.Repositories, y.Repositories);
    }

    [Fact]
    public void UnparseableReleaseVersionsAreIgnored()
    {
        var r = Assert.Single(Run("12.4", new[] { Installed(A, "Alpha") }, Pkg(A, ("0-beta", "12.0.0.0"), ("2.0.0.0", "12.0.0.0"))).Plugins);
        Assert.Equal("2.0.0.0", r.CompatibleVersion);
    }

    [Fact]
    public void BlockersAreCountedAndPluginsSortedByName()
    {
        var report = ReportBuilder.Build(
            Server,
            T("12.4"),
            new[] { Installed(C, "charlie"), Installed(A, "Alpha"), Installed(B, "beta") },
            new[] { Pkg(A, ("2.0.0.0", "12.0.0.0")) },
            Array.Empty<string>(),
            Now);

        Assert.Equal(new[] { "Alpha", "beta", "charlie" }, report.Plugins.Select(p => p.Name).ToArray());
        Assert.Equal(2, report.BlockerCount);
        Assert.NotEmpty(report.BackupChecklist);
    }
}
