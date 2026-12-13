using System;
using System.Globalization;
using System.Linq;

namespace Jellyfin.Plugin.CanTheyWatch.Checks;

/// <summary>
/// The five checks. Pure functions of <see cref="ItemFacts"/> and <see cref="CheckSettings"/>,
/// so every rule and reason is unit-tested without a server.
/// </summary>
public static class ReadinessRules
{
    /// <summary>Runs all five checks on one entry.</summary>
    /// <param name="position">1-based position in the list.</param>
    /// <param name="facts">What is known about the entry.</param>
    /// <param name="settings">Report settings.</param>
    /// <returns>The entry's results.</returns>
    public static ItemResult Evaluate(int position, ItemFacts facts, CheckSettings settings)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(settings);

        // An entry that is not in the library fails Complete; the other checks have nothing to look at.
        if (facts.IsDangling || facts.IsMissingEpisode)
        {
            var reason = facts.IsDangling
                ? "The list points at an item that is no longer in the library."
                : "Jellyfin knows this episode exists, but it is not in the library.";
            var skip = CheckOutcome.NotChecked("Not in the library.");
            return new ItemResult(position, facts.Id, facts.Name, skip, CheckOutcome.Fail(reason), skip, skip, skip);
        }

        return new ItemResult(
            position,
            facts.Id,
            facts.Name,
            Visible(facts),
            CheckOutcome.Pass("In the library."),
            Quality(facts, settings),
            Language(facts, settings),
            Playable(facts));
    }

    /// <summary>Visible: follows Jellyfin's own verdict; the reason is only an explanation.</summary>
    internal static CheckOutcome Visible(ItemFacts facts)
    {
        if (facts.IsVisible)
        {
            return CheckOutcome.Pass("Visible to this user.");
        }

        return CheckOutcome.Fail(string.IsNullOrWhiteSpace(facts.HiddenReason)
            ? "Hidden from this user by Jellyfin; the reason could not be identified."
            : facts.HiddenReason);
    }

    /// <summary>Quality: shows the resolution; fails only when a minimum is set and the item is below it.</summary>
    internal static CheckOutcome Quality(ItemFacts facts, CheckSettings settings)
    {
        if (!facts.ExpectsVideo)
        {
            return CheckOutcome.NotChecked("Not a video.");
        }

        if (facts.VideoHeight is not { } rawHeight || rawHeight <= 0)
        {
            return CheckOutcome.NotChecked("Resolution unknown: Jellyfin has no video stream details for this item.");
        }

        var height = EffectiveHeight(rawHeight, facts.VideoWidth);
        var label = ResolutionLabel(height);
        if (facts.VideoWidth is > 0 && height != rawHeight)
        {
            label += string.Format(CultureInfo.InvariantCulture, " ({0}x{1})", facts.VideoWidth, rawHeight);
        }

        if (settings.MinimumHeight <= 0)
        {
            return CheckOutcome.Pass(label);
        }

        // 3% slack: encodes cropped by a few pixels (1916x796) still count as 1080p.
        return height * 100L >= settings.MinimumHeight * 97L
            ? CheckOutcome.Pass(label)
            : CheckOutcome.Fail(string.Format(
                CultureInfo.InvariantCulture,
                "{0}, below the minimum of {1}.",
                label,
                ResolutionLabel(settings.MinimumHeight)));
    }

    /// <summary>Language: an audio stream in the required language, if one is required.</summary>
    internal static CheckOutcome Language(ItemFacts facts, CheckSettings settings)
    {
        if (!facts.ExpectsVideo)
        {
            return CheckOutcome.NotChecked("Not a video.");
        }

        if (settings.RequiredLanguageCodes.Count == 0)
        {
            return CheckOutcome.NotChecked("No language required: none set for this check or this user.");
        }

        if (!facts.HasAudioStream)
        {
            return CheckOutcome.NotChecked("No audio stream details for this item.");
        }

        var known = facts.AudioLanguages
            .Where(l => !string.IsNullOrWhiteSpace(l) && !IsUndetermined(l))
            .ToList();

        if (known.Any(l => settings.RequiredLanguageCodes.Contains(l.Trim(), StringComparer.OrdinalIgnoreCase)))
        {
            return CheckOutcome.Pass("Has " + settings.RequiredLanguageLabel + " audio.");
        }

        if (known.Count == 0)
        {
            return CheckOutcome.NotChecked("The audio language is not tagged in the file.");
        }

        return CheckOutcome.Fail(string.Format(
            CultureInfo.InvariantCulture,
            "No {0} audio. Audio: {1}.",
            settings.RequiredLanguageLabel,
            string.Join(", ", known.Distinct(StringComparer.OrdinalIgnoreCase))));
    }

    /// <summary>Playable: the file is there and Jellyfin has read its media information.</summary>
    internal static CheckOutcome Playable(ItemFacts facts)
    {
        switch (facts.File)
        {
            case FileState.Missing:
                return CheckOutcome.Fail("The file is missing from disk.");
            case FileState.TimedOut:
                return CheckOutcome.NotChecked("The storage did not answer in time, so the file was not checked.");
        }

        if (facts.ExpectsVideo && !facts.HasVideoStream)
        {
            return CheckOutcome.Fail("Jellyfin has no video stream for this item. A library scan may fix it; if not, the file may be damaged.");
        }

        if (facts.RunTimeTicks is not > 0)
        {
            return CheckOutcome.Fail("Jellyfin has no running time for this item. A library scan may fix it; if not, the file may be damaged.");
        }

        return facts.File == FileState.NotLocal
            ? CheckOutcome.Pass("Media information present (not a local file, so the file itself was not checked).")
            : CheckOutcome.Pass("File present, media information present.");
    }

    /// <summary>
    /// The 16:9 height a picture counts as. A widescreen film at 1920x800 is a 1080p film with
    /// black bars removed, so it counts as 1080, not 800. Width x 9/16, rounded, if that is larger.
    /// </summary>
    internal static int EffectiveHeight(int height, int? width)
    {
        if (width is not > 0)
        {
            return height;
        }

        var fromWidth = (int)Math.Round(width.Value * 9 / 16.0, MidpointRounding.AwayFromZero);
        return Math.Max(height, fromWidth);
    }

    /// <summary>Common name for a video height: 2160 is "2160p (4K)", 1080 is "1080p".</summary>
    internal static string ResolutionLabel(int height)
    {
        var p = height.ToString(CultureInfo.InvariantCulture) + "p";
        return height >= 2000 ? p + " (4K)" : p;
    }

    private static bool IsUndetermined(string language)
    {
        var l = language.Trim();
        return l.Equals("und", StringComparison.OrdinalIgnoreCase)
            || l.Equals("unk", StringComparison.OrdinalIgnoreCase)
            || l.Equals("mis", StringComparison.OrdinalIgnoreCase)
            || l.Equals("zxx", StringComparison.OrdinalIgnoreCase);
    }
}
