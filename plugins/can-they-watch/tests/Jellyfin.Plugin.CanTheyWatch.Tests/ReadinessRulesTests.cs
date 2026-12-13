using System;
using Jellyfin.Plugin.CanTheyWatch.Checks;
using Xunit;

namespace Jellyfin.Plugin.CanTheyWatch.Tests;

public class ReadinessRulesTests
{
    private static readonly CheckSettings NoRequirements = new();

    private static readonly CheckSettings English1080 = new()
    {
        MinimumHeight = 1080,
        RequiredLanguageLabel = "English",
        RequiredLanguageCodes = new[] { "en", "eng", "en-US" }
    };

    private static ItemFacts Good() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Film (2020)",
        IsVisible = true,
        File = FileState.Found,
        HasVideoStream = true,
        VideoHeight = 1080,
        VideoWidth = 1920,
        RunTimeTicks = TimeSpan.FromMinutes(90).Ticks,
        HasAudioStream = true,
        AudioLanguages = new[] { "eng" }
    };

    [Fact]
    public void GoodItemPassesEverything()
    {
        var r = ReadinessRules.Evaluate(1, Good(), English1080);
        Assert.All(r.All, c => Assert.Equal(CheckStatus.Pass, c.Status));
        Assert.Equal("1080p", r.Quality.Detail);
    }

    [Fact]
    public void DanglingEntryFailsCompleteOnly()
    {
        var r = ReadinessRules.Evaluate(3, new ItemFacts { Name = "(deleted) x.mkv", IsDangling = true }, English1080);
        Assert.Equal(CheckStatus.Fail, r.Complete.Status);
        Assert.Contains("no longer in the library", r.Complete.Detail, StringComparison.Ordinal);
        Assert.Equal(CheckStatus.NotChecked, r.Visible.Status);
        Assert.Equal(CheckStatus.NotChecked, r.Playable.Status);
        Assert.Equal(3, r.Position);
    }

    [Fact]
    public void MissingEpisodeFailsComplete()
    {
        var r = ReadinessRules.Evaluate(1, new ItemFacts { Name = "Show S01E03", IsMissingEpisode = true }, NoRequirements);
        Assert.Equal(CheckStatus.Fail, r.Complete.Status);
        Assert.Contains("not in the library", r.Complete.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void HiddenItemShowsTheNamedReason()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { IsVisible = false, HiddenReason = "Rated M, above this user's maximum rating." }, NoRequirements);
        Assert.Equal(CheckStatus.Fail, r.Visible.Status);
        Assert.Equal("Rated M, above this user's maximum rating.", r.Visible.Detail);
    }

    [Fact]
    public void HiddenItemWithoutReasonSaysSo()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { IsVisible = false, HiddenReason = null }, NoRequirements);
        Assert.Equal(CheckStatus.Fail, r.Visible.Status);
        Assert.Contains("could not be identified", r.Visible.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void NoMinimumShowsResolutionButNeverFails()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { VideoHeight = 480, VideoWidth = 640 }, NoRequirements);
        Assert.Equal(CheckStatus.Pass, r.Quality.Status);
        Assert.Equal("480p", r.Quality.Detail);
    }

    [Fact]
    public void BelowMinimumFails()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { VideoHeight = 720, VideoWidth = 1280 }, English1080);
        Assert.Equal(CheckStatus.Fail, r.Quality.Status);
        Assert.Equal("720p, below the minimum of 1080p.", r.Quality.Detail);
    }

    [Theory]
    [InlineData(1920, 800, 1080)] // 2.40:1 film: 1080p with the bars cropped
    [InlineData(3840, 1600, 2160)]
    [InlineData(1440, 1080, 1080)] // 4:3 keeps its height
    [InlineData(1280, 536, 720)]
    public void WidescreenCountsByWidth(int width, int height, int expected)
    {
        Assert.Equal(expected, ReadinessRules.EffectiveHeight(height, width));
    }

    [Fact]
    public void WidescreenFilmMeets1080AndShowsItsSize()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { VideoWidth = 1920, VideoHeight = 800 }, English1080);
        Assert.Equal(CheckStatus.Pass, r.Quality.Status);
        Assert.Equal("1080p (1920x800)", r.Quality.Detail);
    }

    [Fact]
    public void SlightCropStillMeetsMinimum()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { VideoWidth = 1904, VideoHeight = 800 }, English1080);
        Assert.Equal(CheckStatus.Pass, r.Quality.Status);
    }

    [Fact]
    public void UnknownResolutionIsNotChecked()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { VideoHeight = null }, English1080);
        Assert.Equal(CheckStatus.NotChecked, r.Quality.Status);
    }

    [Fact]
    public void FourKLabel()
    {
        Assert.Equal("2160p (4K)", ReadinessRules.ResolutionLabel(2160));
    }

    [Fact]
    public void LanguageMatchesAnyCodeCaseInsensitively()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { AudioLanguages = new[] { "fre", "ENG" } }, English1080);
        Assert.Equal(CheckStatus.Pass, r.Language.Status);
        Assert.Equal("Has English audio.", r.Language.Detail);
    }

    [Fact]
    public void WrongLanguageFailsAndListsWhatThereIs()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { AudioLanguages = new[] { "jpn", "jpn", "fre" } }, English1080);
        Assert.Equal(CheckStatus.Fail, r.Language.Status);
        Assert.Equal("No English audio. Audio: jpn, fre.", r.Language.Detail);
    }

    [Fact]
    public void UntaggedAudioIsNotChecked()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { AudioLanguages = new[] { "und", "" } }, English1080);
        Assert.Equal(CheckStatus.NotChecked, r.Language.Status);
    }

    [Fact]
    public void NoLanguageRequiredIsNotChecked()
    {
        var r = ReadinessRules.Evaluate(1, Good(), NoRequirements);
        Assert.Equal(CheckStatus.NotChecked, r.Language.Status);
    }

    [Fact]
    public void NoAudioStreamIsNotChecked()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { HasAudioStream = false, AudioLanguages = Array.Empty<string>() }, English1080);
        Assert.Equal(CheckStatus.NotChecked, r.Language.Status);
    }

    [Fact]
    public void NonVideoSkipsVideoChecks()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { ExpectsVideo = false, HasVideoStream = false, VideoHeight = null }, English1080);
        Assert.Equal(CheckStatus.NotChecked, r.Quality.Status);
        Assert.Equal(CheckStatus.NotChecked, r.Language.Status);
        Assert.Equal(CheckStatus.Pass, r.Playable.Status);
    }

    [Fact]
    public void MissingFileFails()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { File = FileState.Missing }, NoRequirements);
        Assert.Equal(CheckStatus.Fail, r.Playable.Status);
        Assert.Equal("The file is missing from disk.", r.Playable.Detail);
    }

    [Fact]
    public void StorageTimeoutIsNotAFailure()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { File = FileState.TimedOut }, NoRequirements);
        Assert.Equal(CheckStatus.NotChecked, r.Playable.Status);
    }

    [Fact]
    public void NoVideoStreamFails()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { HasVideoStream = false }, NoRequirements);
        Assert.Equal(CheckStatus.Fail, r.Playable.Status);
        Assert.Contains("no video stream", r.Playable.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    public void NoRuntimeFails(long? ticks)
    {
        var r = ReadinessRules.Evaluate(1, Good() with { RunTimeTicks = ticks }, NoRequirements);
        Assert.Equal(CheckStatus.Fail, r.Playable.Status);
        Assert.Contains("no running time", r.Playable.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoteItemPassesWithoutFileCheck()
    {
        var r = ReadinessRules.Evaluate(1, Good() with { File = FileState.NotLocal }, NoRequirements);
        Assert.Equal(CheckStatus.Pass, r.Playable.Status);
        Assert.Contains("not a local file", r.Playable.Detail, StringComparison.Ordinal);
    }
}
