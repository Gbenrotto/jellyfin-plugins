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
    private static readonly Version Server1011 = new(10, 11, 11, 0);
    private static readonly Version Server121 = new(12, 1, 0, 0);
    private static readonly DateTime Now = new(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc);

    private static UpgradeTarget T(string text)
    {
        Assert.True(UpgradeTarget.TryParse(text, out var t));
        return t;
    }

    private static InstalledPlugin Installed(Guid id, string name, string version = "1.0.0.0", string abi = "10.11.0.0")
        => new(id, name, version, abi, "Active");

    private static PreflightReport Run(string target, InstalledPlugin[] installed, params RepositoryPackage[] packages)
        => ReportBuilder.Build(Server1011, T(target), installed, packages, Array.Empty<string>(), Now);

    private static RepositoryPackage Pkg(Guid id, string name, params (string Version, string? Abi)[] releases)
        => new(id, name, "Repo1", releases.Select(r => new PackageRelease(r.Version, r.Abi, null)).ToList());

    private static PluginResult Single(PreflightReport report) => Assert.Single(report.Plugins);

    [Fact]
    public void ReadyWhenTheUpdaterWillInstallABuildForTheTargetLine()
    {
        var report = Run("12.4", new[] { Installed(A, "Alpha") }, Pkg(A, "Alpha", ("1.0.0.0", "10.11.0.0"), ("2.0.0.0", "12.0.0.0"), ("3.0.0.0", "13.0.0.0")));

        var r = Single(report);
        Assert.Equal(Verdict.Ready, r.Verdict);
        Assert.Equal("2.0.0.0", r.CompatibleVersion);
        Assert.Equal("3.0.0.0", r.NewestVersion);
        Assert.True(report.SafeToUpgrade);
        Assert.Equal("12.4", report.Target);
    }

    [Fact]
    public void SameVersionOnBothLinesNeedsAManualInstall()
    {
        var r = Single(Run("12.4", new[] { Installed(A, "Streamyfin", "0.70.1.0") }, Pkg(A, "Streamyfin", ("0.70.1.0", "10.11.0.0"), ("0.70.1.0", "12.0.0.0"))));
        Assert.Equal(Verdict.ManualInstall, r.Verdict);
        Assert.False(r.IsBlocker);
        Assert.Contains("not newer than the installed version", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void SameVersionWhereTheOldLineIsListedFirstIsNotReady()
    {
        // Jellyfin installs whichever is listed first: here the 10.11 build.
        var r = Single(Run("12.4", new[] { Installed(A, "Alpha") }, Pkg(A, "Alpha", ("2.0.0.0", "10.11.0.0"), ("2.0.0.0", "12.0.0.0"))));
        Assert.Equal(Verdict.ManualInstall, r.Verdict);
        Assert.Contains("would install 2.0.0.0 (declared for 10.11.0.0)", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void SameVersionAcrossRepositoriesUsesRepositoryOrder()
    {
        var repoA = new RepositoryPackage(A, "Alpha", "A", new[] { new PackageRelease("2.0.0.0", "10.11.0.0", null) });
        var repoB = new RepositoryPackage(A, "Alpha", "B", new[] { new PackageRelease("2.0.0.0", "12.0.0.0", null) });
        Assert.Equal(Verdict.ManualInstall, Single(Run("12.4", new[] { Installed(A, "Alpha") }, repoA, repoB)).Verdict);
        Assert.Equal(Verdict.Ready, Single(Run("12.4", new[] { Installed(A, "Alpha") }, repoB, repoA)).Verdict);
    }

    [Fact]
    public void AlreadyInstalledBuildForTheLineIsReady()
    {
        var plugin = Installed(A, "Enhanced", "12.18.0.0", "12.0.0.0");
        var r = ReportBuilder.Build(Server121, T("12.4"), new[] { plugin }, new[] { Pkg(A, "Enhanced", ("12.18.0.0", "12.0.0.0"), ("11.9.0.0", "10.11.0.0")) }, Array.Empty<string>(), Now).Plugins.Single();
        Assert.Equal(Verdict.Ready, r.Verdict);
        Assert.Contains("Already installed", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void NeverAdvisesADowngrade()
    {
        // Installed 1.2 (no targetAbi); only 1.0 is declared for 12.x.
        var plugin = Installed(A, "Delta", "1.2.0.0", string.Empty);
        var r = ReportBuilder.Build(Server121, T("12.4"), new[] { plugin }, new[] { Pkg(A, "Delta", ("1.2.0.0", ""), ("1.0.0.0", "12.0.0.0")) }, Array.Empty<string>(), Now).Plugins.Single();
        Assert.DoesNotContain("Install 1.0.0.0 by hand", r.Reason, StringComparison.Ordinal);
        Assert.Contains("older than the installed 1.2.0.0", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void DisabledPluginsAreNeverReadyByUpdateAndNeverBlock()
    {
        var plugin = Installed(A, "Gamma") with { IsEnabled = false, Status = "Disabled" };
        var r = Single(Run("12.4", new[] { plugin }, Pkg(A, "Gamma", ("2.0.0.0", "12.0.0.0"))));
        Assert.Equal(Verdict.ManualInstall, r.Verdict);
        Assert.Contains("does not update disabled plugins", r.Reason, StringComparison.Ordinal);
        Assert.False(r.IsBlocker);

        var notYet = Single(Run("12.4", new[] { plugin }, Pkg(A, "Gamma", ("1.0.0.0", "10.11.0.0"))));
        Assert.False(notYet.IsBlocker);
    }

    [Fact]
    public void AnUnreadableTargetAbiWarnsThatTheUpdaterWillFailAndRemovesReady()
    {
        var report = Run(
            "12.4",
            new[] { Installed(A, "Alpha"), Installed(B, "Bad") },
            Pkg(A, "Alpha", ("2.0.0.0", "12.0.0.0")),
            Pkg(B, "Bad", ("3.0.0.0", "12")));

        Assert.Single(report.Warnings);
        Assert.Contains("will fail", report.Warnings[0], StringComparison.Ordinal);
        Assert.All(report.Plugins, p => Assert.NotEqual(Verdict.Ready, p.Verdict));
    }

    [Fact]
    public void AnUnreadableTargetAbiForAPluginNotInstalledDoesNotWarn()
    {
        var report = Run("12.4", new[] { Installed(A, "Alpha") }, Pkg(A, "Alpha", ("2.0.0.0", "12.0.0.0")), Pkg(B, "Other", ("3.0.0.0", "12")));
        Assert.Empty(report.Warnings);
        Assert.Equal(Verdict.Ready, Single(report).Verdict);
    }

    [Fact]
    public void AutoUpdateOffNeedsAManualInstall()
    {
        var r = Single(Run("12.4", new[] { Installed(A, "Foxtrot") with { AutoUpdate = false } }, Pkg(A, "Foxtrot", ("2.0.0.0", "12.0.0.0"))));
        Assert.Contains("auto-update is off", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void WholeLineTargetAcceptsAnyMinorOnTheLine()
    {
        var pkg = Pkg(A, "Alpha", ("2.0.0.0", "12.4.0.0"));
        Assert.Equal(Verdict.Ready, Single(Run("12", new[] { Installed(A, "Alpha") }, pkg)).Verdict);
        Assert.Equal(Verdict.NotYet, Single(Run("12.2", new[] { Installed(A, "Alpha") }, pkg)).Verdict);
    }

    [Fact]
    public void NotYetBlocksAndDoesNotClaimBreakage()
    {
        var report = Run("12.4", new[] { Installed(B, "Beta") }, Pkg(B, "Beta", ("1.4.0.0", "10.11.0.0")));
        var r = Single(report);
        Assert.Equal(Verdict.NotYet, r.Verdict);
        Assert.True(r.IsBlocker);
        Assert.Contains("may still load", r.Reason, StringComparison.Ordinal);
        Assert.Equal(new[] { "Beta" }, report.Blockers);
    }

    [Fact]
    public void WithinTheSameLineALoadedPluginDoesNotBlock()
    {
        var echo = Installed(B, "Echo");
        var report = ReportBuilder.Build(Server121, T("12.4"), new[] { echo }, new[] { Pkg(B, "Echo", ("1.0.0.0", "10.11.0.0")) }, Array.Empty<string>(), Now);
        Assert.False(Single(report).IsBlocker);
        Assert.True(report.SafeToUpgrade);
    }

    [Fact]
    public void EmptyTargetAbiIsShownAsNothingStated()
    {
        var r = Single(Run("12.4", new[] { Installed(B, "Beta") }, Pkg(B, "Beta", ("1.0.0.0", ""))));
        Assert.Contains("declared for nothing stated", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownWhenNoRepositoryListsThePlugin()
    {
        var r = Single(Run("12.4", new[] { Installed(C, "Hand installed") }));
        Assert.Equal(Verdict.Unknown, r.Verdict);
        Assert.Contains("declares 10.11.x, not 12.x", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void HandInstalledBuildDeclaringTheTargetLineIsReady()
    {
        var r = Single(Run("12.4", new[] { Installed(C, "Golf", "1.0.0.0", "12.0.0.0") }));
        Assert.Equal(Verdict.Ready, r.Verdict);
    }

    [Fact]
    public void UnknownWithoutMetaJsonDoesNotInventATarget()
    {
        var r = Single(Run("12.4", new[] { Installed(C, "No meta") with { HasManifestFile = false } }));
        Assert.Contains("without a meta.json", r.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("declares", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownMentionsUnreadableRepositories()
    {
        var report = ReportBuilder.Build(Server1011, T("12.4"), new[] { Installed(C, "X") }, Array.Empty<RepositoryPackage>(), new[] { "Broken" }, Now);
        Assert.Contains("1 could not be read", Single(report).Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ReusedIdUnderAnotherNameIsFlagged()
    {
        var r = Single(Run("12.4", new[] { Installed(A, "ProviderStuff") }, Pkg(A, "HDD Display", ("2.0.0.0", "12.0.0.0"))));
        Assert.Contains("lists this ID as \"HDD Display\"", r.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void BuiltInPluginsAreNeverBlockers()
    {
        var tmdb = new InstalledPlugin(Guid.NewGuid(), "TMDb", "10.11.11.0", null, "Active", IsBuiltIn: true);
        var report = Run("12.4", new[] { tmdb });
        Assert.Equal(Verdict.BuiltIn, Single(report).Verdict);
        Assert.True(report.SafeToUpgrade);
    }

    [Fact]
    public void BlockersComeFirstThenByName()
    {
        var report = Run(
            "12.4",
            new[] { Installed(C, "charlie"), Installed(A, "Alpha"), Installed(B, "beta") },
            Pkg(A, "Alpha", ("2.0.0.0", "12.0.0.0")));

        Assert.Equal(new[] { "beta", "charlie", "Alpha" }, report.Plugins.Select(p => p.Name).ToArray());
        Assert.Equal(2, report.BlockerCount);
        Assert.Equal(new[] { "beta", "charlie" }, report.Blockers);
    }

    [Fact]
    public void RepositoryOrderDoesNotChangeTheRepositoryList()
    {
        var r1 = new RepositoryPackage(A, "D", "R1", new[] { new PackageRelease("5.0.0.0", "12.0.0.0", null) });
        var r2 = new RepositoryPackage(A, "D", "R2", new[] { new PackageRelease("5.0.0.0", "12.0.0.0", null) });
        var x = Single(Run("12.4", new[] { Installed(A, "D") }, r1, r2));
        var y = Single(Run("12.4", new[] { Installed(A, "D") }, r2, r1));
        Assert.Equal(x.Repositories, y.Repositories);
        Assert.Equal(x.Verdict, y.Verdict);
    }
}
