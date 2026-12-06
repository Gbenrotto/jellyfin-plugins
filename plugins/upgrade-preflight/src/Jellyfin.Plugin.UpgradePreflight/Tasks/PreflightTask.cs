using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.UpgradePreflight.Reporting;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.UpgradePreflight.Tasks;

/// <summary>Weekly refresh of the report, so the page loads instantly and shows progress over time.</summary>
public class PreflightTask : IScheduledTask
{
    private readonly ReportService _reports;

    /// <summary>Initializes a new instance of the <see cref="PreflightTask"/> class.</summary>
    public PreflightTask(ReportService reports)
    {
        _reports = reports;
    }

    /// <inheritdoc />
    public string Name => "Upgrade preflight check";

    /// <inheritdoc />
    public string Key => "UpgradePreflightCheck";

    /// <inheritdoc />
    public string Description => "Checks installed plugins against the target Jellyfin version. Changes nothing.";

    /// <inheritdoc />
    public string Category => "Upgrade Preflight";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        progress.Report(0);
        await _reports.RefreshAsync(_reports.ResolveTarget(null), cancellationToken).ConfigureAwait(false);
        progress.Report(100);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.WeeklyTrigger,
            DayOfWeek = DayOfWeek.Sunday,
            TimeOfDayTicks = TimeSpan.FromHours(3).Ticks
        };
    }
}
