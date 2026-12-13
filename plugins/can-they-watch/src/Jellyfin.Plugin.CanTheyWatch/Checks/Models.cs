using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.CanTheyWatch.Checks;

/// <summary>Result of one check on one item.</summary>
public enum CheckStatus
{
    /// <summary>The item passes this check.</summary>
    Pass,

    /// <summary>The item fails this check: the list is not ready.</summary>
    Fail,

    /// <summary>The check could not be made (missing information or not applicable). Does not fail the list.</summary>
    NotChecked
}

/// <summary>A check's status with a one-line reason a person can act on.</summary>
/// <param name="Status">Pass, Fail or NotChecked.</param>
/// <param name="Detail">Plain-language reason or value.</param>
public sealed record CheckOutcome(CheckStatus Status, string Detail)
{
    /// <summary>Makes a pass.</summary>
    public static CheckOutcome Pass(string detail) => new(CheckStatus.Pass, detail);

    /// <summary>Makes a fail.</summary>
    public static CheckOutcome Fail(string detail) => new(CheckStatus.Fail, detail);

    /// <summary>Makes a not-checked result.</summary>
    public static CheckOutcome NotChecked(string detail) => new(CheckStatus.NotChecked, detail);
}

/// <summary>Whether the item's file was found.</summary>
public enum FileState
{
    /// <summary>The file or folder exists.</summary>
    Found,

    /// <summary>The path does not exist.</summary>
    Missing,

    /// <summary>The storage did not answer in time.</summary>
    TimedOut,

    /// <summary>Not a local file (for example a stream URL), so not checked.</summary>
    NotLocal
}

/// <summary>
/// Everything the rules need to know about one entry of a list. Gathered from Jellyfin by
/// <c>FactsCollector</c>; built by hand in tests. The rules never call Jellyfin.
/// </summary>
public sealed record ItemFacts
{
    /// <summary>Gets the item id, or null for a playlist entry whose item no longer exists.</summary>
    public Guid? Id { get; init; }

    /// <summary>Gets the display name (for example "Series S01E02 Title").</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the entry points at nothing (item deleted).</summary>
    public bool IsDangling { get; init; }

    /// <summary>Gets a value indicating whether this is an episode Jellyfin knows of but does not have.</summary>
    public bool IsMissingEpisode { get; init; }

    /// <summary>Gets a value indicating whether Jellyfin shows the item to the user.</summary>
    public bool IsVisible { get; init; }

    /// <summary>Gets the reason the item is hidden, when it is and the reason could be named.</summary>
    public string? HiddenReason { get; init; }

    /// <summary>Gets the file state.</summary>
    public FileState File { get; init; }

    /// <summary>Gets a value indicating whether the item is expected to have video (films, episodes, videos).</summary>
    public bool ExpectsVideo { get; init; } = true;

    /// <summary>Gets a value indicating whether the item has a video stream in Jellyfin's media info.</summary>
    public bool HasVideoStream { get; init; }

    /// <summary>Gets the height in pixels of the first video stream, if known.</summary>
    public int? VideoHeight { get; init; }

    /// <summary>Gets the width in pixels of the first video stream, if known.</summary>
    public int? VideoWidth { get; init; }

    /// <summary>Gets the runtime in ticks, if known.</summary>
    public long? RunTimeTicks { get; init; }

    /// <summary>Gets the languages of the audio streams as Jellyfin stores them (usually ISO 639-2, such as "eng").</summary>
    public IReadOnlyList<string> AudioLanguages { get; init; } = Array.Empty<string>();

    /// <summary>Gets a value indicating whether the item has any audio stream.</summary>
    public bool HasAudioStream { get; init; }
}

/// <summary>Settings for one report.</summary>
public sealed record CheckSettings
{
    /// <summary>
    /// Gets the minimum resolution as a 16:9 height (720, 1080, 2160); 0 means no minimum
    /// (resolution is shown, never failed).
    /// </summary>
    public int MinimumHeight { get; init; }

    /// <summary>Gets the required language as the admin or user set it (for example "English" or "eng"), or null.</summary>
    public string? RequiredLanguageLabel { get; init; }

    /// <summary>
    /// Gets every code that counts as the required language (for example "en", "eng"),
    /// case-insensitive. Empty means no language is required.
    /// </summary>
    public IReadOnlyCollection<string> RequiredLanguageCodes { get; init; } = Array.Empty<string>();
}

/// <summary>The five checks for one entry.</summary>
/// <param name="Position">1-based position in the list.</param>
/// <param name="Id">Item id, if the item exists.</param>
/// <param name="Name">Display name.</param>
/// <param name="Visible">Can this user see it.</param>
/// <param name="Complete">Is it actually in the library.</param>
/// <param name="Quality">Resolution against the minimum.</param>
/// <param name="Language">Audio in the required language.</param>
/// <param name="Playable">File and media information present.</param>
public sealed record ItemResult(
    int Position,
    Guid? Id,
    string Name,
    CheckOutcome Visible,
    CheckOutcome Complete,
    CheckOutcome Quality,
    CheckOutcome Language,
    CheckOutcome Playable)
{
    /// <summary>Gets the five outcomes in display order.</summary>
    [JsonIgnore]
    public IEnumerable<CheckOutcome> All => new[] { Visible, Complete, Quality, Language, Playable };
}
