using System;
using System.Linq;
using Jellyfin.Plugin.UpgradePreflight.Reporting;
using Xunit;

namespace Jellyfin.Plugin.UpgradePreflight.Tests;

public class ReportBuilderTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();
    private static readonly Version Server = new(10, 11, 11, 0);
    private static readonly Version Target = new(12, 4, 0, 0);
    private static readonly DateTime Now = new(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc);

    private static InstalledPlugin Installed(Guid id, string name, string abi = "10.11.0.0")
        => new(id, name, "1.0.0.0", abi, "Active");

    [Fact]
    public void ReadyWhenARepositoryListsABuildForTheTargetLine()
    {
        var pkg = new RepositoryPackage(A, "Alpha", "Repo1", new[]
        {
            new PackageRelease("1.0.0.0", "10.11.0.0", null),
            new PackageRelease("2.0.0.0", "12.0.0.0", "2026-09-10"),
            new PackageRelease("3.0.0.0", "13.0.0.0", "2026-12-01"),
        });

        var report = ReportBuilder.Build(Server, Target, new[] { Installed(A, "Alpha") }, new[] { pkg }, Array.Empty<string>(), Now);

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.Ready, r.Verdict);
        Assert.Equal("2.0.0.0", r.CompatibleVersion); // newest release that fits 12.4, not the 13 build
        Assert.Equal("3.0.0.0", r.NewestVersion);
        Assert.True(report.SafeToUpgrade);
        Assert.Equal("12.x", report.TargetLine);
    }

    [Fact]
    public void NotYetWhenOnlyOldLineBuildsExist()
    {
        var pkg = new RepositoryPackage(B, "Beta", "Repo1", new[] { new PackageRelease("1.4.0.0", "10.11.0.0", "2026-03-01") });

        var report = ReportBuilder.Build(Server, Target, new[] { Installed(B, "Beta") }, new[] { pkg }, Array.Empty<string>(), Now);

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.NotYet, r.Verdict);
        Assert.Contains("12.x", r.Reason, StringComparison.Ordinal);
        Assert.False(report.SafeToUpgrade);
        Assert.Equal(1, report.BlockerCount);
    }

    [Fact]
    public void UnknownWhenNoRepositoryListsThePlugin()
    {
        var report = ReportBuilder.Build(Server, Target, new[] { Installed(C, "Hand installed") }, Array.Empty<RepositoryPackage>(), Array.Empty<string>(), Now);

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.Unknown, r.Verdict);
        Assert.Contains("rebuild", r.Reason, StringComparison.Ordinal);
        Assert.False(report.SafeToUpgrade);
    }

    [Fact]
    public void ListingsFromSeveralRepositoriesAreMerged()
    {
        var old = new RepositoryPackage(A, "Alpha", "Repo1", new[] { new PackageRelease("1.0.0.0", "10.11.0.0", null) });
        var updated = new RepositoryPackage(A, "Alpha", "Repo2", new[] { new PackageRelease("2.0.0.0", "12.0.0.0", null) });

        var report = ReportBuilder.Build(Server, Target, new[] { Installed(A, "Alpha") }, new[] { old, updated }, Array.Empty<string>(), Now);

        var r = Assert.Single(report.Plugins);
        Assert.Equal(Verdict.Ready, r.Verdict);
        Assert.Equal(new[] { "Repo1", "Repo2" }, r.Repositories.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void BlockersAreCountedAndPluginsSortedByName()
    {
        var ready = new RepositoryPackage(A, "Alpha", "Repo1", new[] { new PackageRelease("2.0.0.0", "12.0.0.0", null) });
        var report = ReportBuilder.Build(
            Server,
            Target,
            new[] { Installed(C, "charlie"), Installed(A, "Alpha"), Installed(B, "beta") },
            new[] { ready },
            new[] { "Broken repo" },
            Now);

        Assert.Equal(new[] { "Alpha", "beta", "charlie" }, report.Plugins.Select(p => p.Name).ToArray());
        Assert.Equal(2, report.BlockerCount);
        Assert.Equal(new[] { "Broken repo" }, report.UnreachableRepositories);
        Assert.NotEmpty(report.BackupChecklist);
    }
}

public class BuiltInPluginTests
{
    [Fact]
    public void BuiltInPluginsAreNeverBlockers()
    {
        var tmdb = new InstalledPlugin(Guid.NewGuid(), "TMDb", "10.11.11.0", null, "Active", IsBuiltIn: true);
        var report = ReportBuilder.Build(
            new Version(10, 11, 11, 0), new Version(12, 4, 0, 0), new[] { tmdb },
            Array.Empty<RepositoryPackage>(), Array.Empty<string>(), DateTime.UtcNow);

        Assert.Equal(Verdict.BuiltIn, Assert.Single(report.Plugins).Verdict);
        Assert.True(report.SafeToUpgrade);
    }
}
