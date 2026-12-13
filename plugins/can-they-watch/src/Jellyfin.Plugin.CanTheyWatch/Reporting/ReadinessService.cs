using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CanTheyWatch.Checks;
using Jellyfin.Plugin.CanTheyWatch.Configuration;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CanTheyWatch.Reporting;

/// <summary>Why a report could not be built.</summary>
public enum RunProblem
{
    /// <summary>No problem.</summary>
    None,

    /// <summary>No playlist, collection or series with that id.</summary>
    ListNotFound,

    /// <summary>No user with that id.</summary>
    UserNotFound
}

/// <summary>
/// Builds reports and keeps the last one per list and user. One report is built at a time;
/// reading a saved report never waits.
/// </summary>
public class ReadinessService
{
    private readonly FactsCollector _collector;
    private readonly ILogger<ReadinessService> _logger;
    private readonly SemaphoreSlim _buildLock = new(1, 1);
    private ReportStore? _store;

    /// <summary>Initializes a new instance of the <see cref="ReadinessService"/> class.</summary>
    public ReadinessService(FactsCollector collector, ILogger<ReadinessService> logger)
    {
        _collector = collector;
        _logger = logger;
    }

    private static Plugin Self => Plugin.Instance
        ?? throw new InvalidOperationException("Can They Watch is not initialised.");

    private ReportStore Store => _store ??= new ReportStore(Self.DataFolderPath);

    /// <summary>The lists an admin can pick.</summary>
    public IReadOnlyList<ListChoice> ListChoices() => _collector.ListChoices();

    /// <summary>The saved report for a list and user, or null if none has been built.</summary>
    public ReadinessReport? GetSaved(Guid listId, Guid userId) => Store.Get(listId, userId);

    /// <summary>Builds a fresh report, saves it and returns it.</summary>
    public async Task<(ReadinessReport? Report, RunProblem Problem)> RunAsync(Guid listId, Guid userId, CancellationToken cancellationToken)
    {
        await _buildLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var list = _collector.FindList(listId);
            if (list is null)
            {
                return (null, RunProblem.ListNotFound);
            }

            var user = _collector.FindUser(userId);
            if (user is null)
            {
                return (null, RunProblem.UserNotFound);
            }

            var config = Self.Configuration;
            config.Clamp();
            var started = DateTime.UtcNow;

            var settings = _collector.Settings(user, config.MinimumHeight, config.RequiredLanguage);
            var (warnings, blocking) = FactsCollector.UserWarnings(user);
            var (entries, truncated) = _collector.Entries(list, config.IncludeSpecials, config.MaxItems);

            var budget = new FileCheckBudget();
            var results = new List<ItemResult>(entries.Count);
            for (var i = 0; i < entries.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(await CheckOneAsync(i + 1, entries[i], user, settings, budget, cancellationToken).ConfigureAwait(false));
            }

            var notes = Notes(list, config, settings, budget);
            var context = new ReportContext(
                list.Id,
                list.Name ?? string.Empty,
                FactsCollector.KindOf(list) ?? string.Empty,
                user.Id,
                user.Username,
                warnings,
                blocking,
                notes,
                truncated);

            var report = ReportBuilder.Build(context, settings, results, DateTime.UtcNow);
            Store.Put(report);

            // Ids and counts only: no names, titles or paths in the log.
            _logger.LogInformation(
                "Can They Watch: list {ListId} for user {UserId}: {Verdict}, {Items} items, {Failing} failing, {Ms} ms",
                list.Id,
                user.Id,
                report.Verdict,
                results.Count,
                results.Count(r => r.All.Any(c => c.Status == CheckStatus.Fail)),
                (int)(DateTime.UtcNow - started).TotalMilliseconds);
            return (report, RunProblem.None);
        }
        finally
        {
            _buildLock.Release();
        }
    }

    /// <summary>Re-checks every saved pair, one after another. A pair whose list or user is gone is skipped.</summary>
    public async Task RunSavedAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = Self.Configuration;
        config.Clamp();
        var saved = config.SavedChecks;
        for (var i = 0; i < saved.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, problem) = await RunAsync(saved[i].ListId, saved[i].UserId, cancellationToken).ConfigureAwait(false);
            if (problem != RunProblem.None)
            {
                _logger.LogInformation("Can They Watch: skipped saved check {Index}: {Problem}", i + 1, problem);
            }

            progress.Report(100.0 * (i + 1) / saved.Length);
        }
    }

    private async Task<ItemResult> CheckOneAsync(int position, FactsCollector.Entry entry, Jellyfin.Database.Implementations.Entities.User user, CheckSettings settings, FileCheckBudget budget, CancellationToken cancellationToken)
    {
        try
        {
            var facts = await _collector.FactsAsync(entry, user, budget, cancellationToken).ConfigureAwait(false);
            return ReadinessRules.Evaluate(position, facts, settings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One bad item must not sink the report.
            _logger.LogWarning(ex, "Can They Watch: could not check item {ItemId}", entry.Item?.Id);
            var skip = CheckOutcome.NotChecked("Could not be checked: " + ex.GetType().Name + ". See the server log.");
            return new ItemResult(position, entry.Item?.Id, entry.Name, skip, skip, skip, skip, skip);
        }
    }

    private static List<string> Notes(MediaBrowser.Controller.Entities.BaseItem list, PluginConfiguration config, CheckSettings settings, FileCheckBudget budget)
    {
        var notes = new List<string>();
        if (list is BoxSet)
        {
            notes.Add("Whether films are missing from this collection is not checked: that needs an online lookup, and this plugin makes none.");
        }

        if (list is Series)
        {
            notes.Add("Missing episodes are listed only when Jellyfin's metadata knows about them.");
            if (!config.IncludeSpecials)
            {
                notes.Add("Specials (season 0) are left out.");
            }
        }

        if (settings.MinimumHeight == 0)
        {
            notes.Add("No minimum resolution is set, so resolution is shown but never fails an item.");
        }

        if (settings.RequiredLanguageCodes.Count == 0)
        {
            notes.Add("No language is set for this check or this user, so audio language is not checked.");
        }

        if (budget.Exhausted)
        {
            notes.Add("The storage stopped answering, so the remaining files were not checked.");
        }

        return notes;
    }
}
