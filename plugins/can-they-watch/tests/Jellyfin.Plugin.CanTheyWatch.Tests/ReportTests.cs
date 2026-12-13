using System;
using System.Collections.Generic;
using System.IO;
using Jellyfin.Plugin.CanTheyWatch.Checks;
using Jellyfin.Plugin.CanTheyWatch.Configuration;
using Jellyfin.Plugin.CanTheyWatch.Reporting;
using Xunit;

namespace Jellyfin.Plugin.CanTheyWatch.Tests;

public class ReportTests
{
    private static readonly CheckOutcome Ok = CheckOutcome.Pass("ok");
    private static readonly DateTime Now = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);

    private static ReportContext Context(bool blocking = false, bool truncated = false) =>
        new(Guid.NewGuid(), "Kids night", "Playlist", Guid.NewGuid(), "Sam", Array.Empty<string>(), blocking, Array.Empty<string>(), truncated);

    private static ItemResult Item(int position, CheckOutcome? visible = null, CheckOutcome? quality = null) =>
        new(position, Guid.NewGuid(), "Item " + position, visible ?? Ok, Ok, quality ?? Ok, CheckOutcome.NotChecked("n/a"), Ok);

    [Fact]
    public void AllPassingIsReady()
    {
        var r = ReportBuilder.Build(Context(), new CheckSettings(), new[] { Item(1), Item(2) }, Now);
        Assert.Equal(ReadinessVerdict.Ready, r.Verdict);
        Assert.Equal("Ready: all 2 items passed every check.", r.Summary);
        Assert.Equal(new CheckCounts(0, 0, 2), r.Counts["Language"]);
    }

    [Fact]
    public void NotCheckedDoesNotFailTheList()
    {
        var r = ReportBuilder.Build(Context(), new CheckSettings(), new[] { Item(1, quality: CheckOutcome.NotChecked("unknown")) }, Now);
        Assert.Equal(ReadinessVerdict.Ready, r.Verdict);
        Assert.Equal("Ready: the item passed every check.", r.Summary);
    }

    [Fact]
    public void OneFailureMakesItNotReady()
    {
        var items = new[] { Item(1), Item(2, visible: CheckOutcome.Fail("hidden")), Item(3, quality: CheckOutcome.Fail("low")) };
        var r = ReportBuilder.Build(Context(), new CheckSettings(), items, Now);
        Assert.Equal(ReadinessVerdict.NotReady, r.Verdict);
        Assert.Equal("Not ready: 2 of 3 items have a problem.", r.Summary);
        Assert.Equal(new CheckCounts(2, 1, 0), r.Counts["Visible"]);
    }

    [Fact]
    public void DisabledAccountIsNotReadyEvenIfItemsPass()
    {
        var r = ReportBuilder.Build(Context(blocking: true), new CheckSettings(), new[] { Item(1) }, Now);
        Assert.Equal(ReadinessVerdict.NotReady, r.Verdict);
        Assert.Equal("Not ready: this account cannot sign in.", r.Summary);
    }

    [Fact]
    public void EmptyListIsNotReady()
    {
        var r = ReportBuilder.Build(Context(), new CheckSettings(), Array.Empty<ItemResult>(), Now);
        Assert.Equal(ReadinessVerdict.NotReady, r.Verdict);
        Assert.Equal("The list is empty.", r.Summary);
    }

    [Fact]
    public void TruncationIsSaid()
    {
        var r = ReportBuilder.Build(Context(truncated: true), new CheckSettings(), new[] { Item(1) }, Now);
        Assert.True(r.Truncated);
        Assert.EndsWith("Only the first part of the list was checked.", r.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void RequiredLanguageShownOnlyWhenSet()
    {
        var none = ReportBuilder.Build(Context(), new CheckSettings { RequiredLanguageLabel = "English" }, new[] { Item(1) }, Now);
        Assert.Null(none.RequiredLanguage);
        var set = ReportBuilder.Build(Context(), new CheckSettings { RequiredLanguageLabel = "English", RequiredLanguageCodes = new[] { "eng" } }, new[] { Item(1) }, Now);
        Assert.Equal("English", set.RequiredLanguage);
    }

    [Fact]
    public void StoreRoundTripsAndReplaces()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctw-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ctx = Context();
            var first = ReportBuilder.Build(ctx, new CheckSettings(), new[] { Item(1) }, Now);
            new ReportStore(dir).Put(first);
            var second = ReportBuilder.Build(ctx, new CheckSettings(), new[] { Item(1, visible: CheckOutcome.Fail("Rated M")) }, Now.AddHours(1));
            new ReportStore(dir).Put(second);

            var read = new ReportStore(dir).Get(ctx.ListId, ctx.UserId);
            Assert.NotNull(read);
            Assert.Equal(ReadinessVerdict.NotReady, read!.Verdict);
            Assert.Equal("Rated M", read.Items[0].Visible.Detail);
            Assert.Equal(CheckStatus.Fail, read.Items[0].Visible.Status);
            Assert.Null(new ReportStore(dir).Get(Guid.NewGuid(), ctx.UserId));
            Assert.False(File.Exists(Path.Combine(dir, ReportStore.FileName + ".tmp")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CorruptStoreIsIgnoredAndReplaced()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, ReportStore.FileName), "{ not json");
            var store = new ReportStore(dir);
            var ctx = Context();
            Assert.Null(store.Get(ctx.ListId, ctx.UserId));
            store.Put(ReportBuilder.Build(ctx, new CheckSettings(), new[] { Item(1) }, Now));
            Assert.NotNull(new ReportStore(dir).Get(ctx.ListId, ctx.UserId));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void StoreKeepsAtMostTheLimit()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ctw-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportStore(dir);
            ReportContext? first = null;
            for (var i = 0; i < ReportStore.MaxReports + 5; i++)
            {
                var ctx = Context();
                first ??= ctx;
                store.Put(ReportBuilder.Build(ctx, new CheckSettings(), new[] { Item(1) }, Now.AddMinutes(i)));
            }

            Assert.Null(new ReportStore(dir).Get(first!.ListId, first.UserId)); // oldest dropped
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ConfigurationIsClamped()
    {
        var list = Guid.NewGuid();
        var user = Guid.NewGuid();
        var c = new PluginConfiguration
        {
            MinimumHeight = 99999,
            MaxItems = 0,
            RequiredLanguage = new string('x', 65),
            SavedChecks = new[]
            {
                new SavedCheck { ListId = list, UserId = user },
                new SavedCheck { ListId = list, UserId = user },
                new SavedCheck { ListId = Guid.Empty, UserId = user },
                null!
            }
        };
        c.Clamp();
        Assert.Equal(4320, c.MinimumHeight);
        Assert.Equal(1, c.MaxItems);
        Assert.Equal(string.Empty, c.RequiredLanguage);
        Assert.Single(c.SavedChecks);

        var none = new PluginConfiguration { MinimumHeight = -5, MaxItems = 50000, RequiredLanguage = "  eng " };
        none.Clamp();
        Assert.Equal(0, none.MinimumHeight);
        Assert.Equal(PluginConfiguration.MaxItemsLimit, none.MaxItems);
        Assert.Equal("eng", none.RequiredLanguage);
    }

    [Fact]
    public void ItemResultSerialisesWithoutTheComputedList()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Item(1));
        Assert.DoesNotContain("\"All\"", json, StringComparison.Ordinal);
    }
}
