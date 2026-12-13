using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.CanTheyWatch.Checks;

namespace Jellyfin.Plugin.CanTheyWatch.Reporting;

/// <summary>Overall answer for a list and a user.</summary>
public enum ReadinessVerdict
{
    /// <summary>No item fails any check.</summary>
    Ready,

    /// <summary>At least one item fails a check, or the user cannot sign in.</summary>
    NotReady
}

/// <summary>How many items passed, failed or were not checked for one check.</summary>
/// <param name="Pass">Items that passed.</param>
/// <param name="Fail">Items that failed.</param>
/// <param name="NotChecked">Items not checked.</param>
public sealed record CheckCounts(int Pass, int Fail, int NotChecked);

/// <summary>The report the page, the API and the scheduled task share.</summary>
public sealed record ReadinessReport
{
    /// <summary>Gets the list id.</summary>
    public Guid ListId { get; init; }

    /// <summary>Gets the list name.</summary>
    public string ListName { get; init; } = string.Empty;

    /// <summary>Gets the list kind: Playlist, Collection or Series.</summary>
    public string ListKind { get; init; } = string.Empty;

    /// <summary>Gets the user id.</summary>
    public Guid UserId { get; init; }

    /// <summary>Gets the user name (shown to admins only).</summary>
    public string UserName { get; init; } = string.Empty;

    /// <summary>Gets when the report was built (UTC).</summary>
    public DateTime GeneratedUtc { get; init; }

    /// <summary>Gets the verdict.</summary>
    public ReadinessVerdict Verdict { get; init; }

    /// <summary>Gets a one-line summary.</summary>
    public string Summary { get; init; } = string.Empty;

    /// <summary>Gets the minimum resolution used (0 = none).</summary>
    public int MinimumHeight { get; init; }

    /// <summary>Gets the required language used, or null.</summary>
    public string? RequiredLanguage { get; init; }

    /// <summary>Gets problems with the user account that affect every item.</summary>
    public IReadOnlyList<string> UserWarnings { get; init; } = Array.Empty<string>();

    /// <summary>Gets notes about what was and was not checked.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    /// <summary>Gets a value indicating whether the list was cut at the item limit.</summary>
    public bool Truncated { get; init; }

    /// <summary>Gets the counts per check, keyed Visible, Complete, Quality, Language, Playable.</summary>
    public IReadOnlyDictionary<string, CheckCounts> Counts { get; init; } = new Dictionary<string, CheckCounts>();

    /// <summary>Gets the items in list order.</summary>
    public IReadOnlyList<ItemResult> Items { get; init; } = Array.Empty<ItemResult>();
}

/// <summary>Input describing the list and user, gathered from Jellyfin.</summary>
/// <param name="ListId">List id.</param>
/// <param name="ListName">List name.</param>
/// <param name="ListKind">Playlist, Collection or Series.</param>
/// <param name="UserId">User id.</param>
/// <param name="UserName">User name.</param>
/// <param name="UserWarnings">Account problems.</param>
/// <param name="BlockingUserWarning">True when the account cannot watch anything (disabled).</param>
/// <param name="Notes">What was not checked and why.</param>
/// <param name="Truncated">Cut at the item limit.</param>
public sealed record ReportContext(
    Guid ListId,
    string ListName,
    string ListKind,
    Guid UserId,
    string UserName,
    IReadOnlyList<string> UserWarnings,
    bool BlockingUserWarning,
    IReadOnlyList<string> Notes,
    bool Truncated);

/// <summary>Turns item results into a report. Pure.</summary>
public static class ReportBuilder
{
    /// <summary>Builds the report.</summary>
    /// <param name="context">List and user.</param>
    /// <param name="settings">Settings used.</param>
    /// <param name="items">Item results in list order.</param>
    /// <param name="now">Build time (UTC).</param>
    /// <returns>The report.</returns>
    public static ReadinessReport Build(ReportContext context, CheckSettings settings, IReadOnlyList<ItemResult> items, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(items);

        var counts = new Dictionary<string, CheckCounts>
        {
            ["Visible"] = Count(items.Select(i => i.Visible)),
            ["Complete"] = Count(items.Select(i => i.Complete)),
            ["Quality"] = Count(items.Select(i => i.Quality)),
            ["Language"] = Count(items.Select(i => i.Language)),
            ["Playable"] = Count(items.Select(i => i.Playable))
        };

        var failing = items.Count(i => i.All.Any(c => c.Status == CheckStatus.Fail));
        var notReady = failing > 0 || context.BlockingUserWarning;

        string summary;
        if (items.Count == 0)
        {
            summary = "The list is empty.";
        }
        else if (context.BlockingUserWarning)
        {
            summary = "Not ready: this account cannot sign in.";
        }
        else if (failing == 0)
        {
            summary = items.Count == 1 ? "Ready: the item passed every check." : $"Ready: all {items.Count} items passed every check.";
        }
        else
        {
            summary = $"Not ready: {failing} of {items.Count} items have a problem.";
        }

        if (context.Truncated)
        {
            summary += " Only the first part of the list was checked.";
        }

        return new ReadinessReport
        {
            ListId = context.ListId,
            ListName = context.ListName,
            ListKind = context.ListKind,
            UserId = context.UserId,
            UserName = context.UserName,
            GeneratedUtc = now,
            Verdict = notReady || items.Count == 0 ? ReadinessVerdict.NotReady : ReadinessVerdict.Ready,
            Summary = summary,
            MinimumHeight = settings.MinimumHeight,
            RequiredLanguage = settings.RequiredLanguageCodes.Count == 0 ? null : settings.RequiredLanguageLabel,
            UserWarnings = context.UserWarnings,
            Notes = context.Notes,
            Truncated = context.Truncated,
            Counts = counts,
            Items = items
        };
    }

    private static CheckCounts Count(IEnumerable<CheckOutcome> outcomes)
    {
        int pass = 0, fail = 0, notChecked = 0;
        foreach (var o in outcomes)
        {
            switch (o.Status)
            {
                case CheckStatus.Pass: pass++; break;
                case CheckStatus.Fail: fail++; break;
                default: notChecked++; break;
            }
        }

        return new CheckCounts(pass, fail, notChecked);
    }
}
