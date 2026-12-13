using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CanTheyWatch.Reporting;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.CanTheyWatch.Tasks;

/// <summary>Weekly re-check of the saved list and user pairs, so the page shows a recent answer.</summary>
public class RecheckTask : IScheduledTask
{
    private readonly ReadinessService _service;

    /// <summary>Initializes a new instance of the <see cref="RecheckTask"/> class.</summary>
    public RecheckTask(ReadinessService service)
    {
        _service = service;
    }

    /// <inheritdoc />
    public string Name => "Can They Watch: re-check saved lists";

    /// <inheritdoc />
    public string Key => "CanTheyWatchRecheck";

    /// <inheritdoc />
    public string Description => "Re-checks each saved list for its user. Changes nothing.";

    /// <inheritdoc />
    public string Category => "Can They Watch";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        => _service.RunSavedAsync(progress, cancellationToken);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.WeeklyTrigger,
            DayOfWeek = DayOfWeek.Sunday,
            TimeOfDayTicks = TimeSpan.FromHours(4).Ticks
        };
    }
}
