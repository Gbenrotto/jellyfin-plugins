using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.UpgradePreflight.Reporting;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.UpgradePreflight.Api;

/// <summary>
/// Admin-only endpoints. Both return the same report the dashboard page shows.
/// </summary>
[ApiController]
[Route("UpgradePreflight")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces("application/json")]
public class PreflightController : ControllerBase
{
    private readonly ReportService _reports;

    /// <summary>Initializes a new instance of the <see cref="PreflightController"/> class.</summary>
    public PreflightController(ReportService reports)
    {
        _reports = reports;
    }

    /// <summary>Gets the last report, building one first if none exists.</summary>
    [HttpGet("Report")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<PreflightReport>> GetReport(CancellationToken cancellationToken)
    {
        var cached = await _reports.GetCachedAsync(cancellationToken).ConfigureAwait(false);
        return cached ?? await _reports.RefreshAsync(_reports.ResolveTarget(null), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds a fresh report. POST because it downloads repository manifests.</summary>
    /// <param name="target">Version to check against, e.g. 12.4 or 13. Optional.</param>
    [HttpPost("Report/Refresh")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<PreflightReport>> Refresh([FromQuery] string? target, CancellationToken cancellationToken)
    {
        return await _reports.RefreshAsync(_reports.ResolveTarget(target), cancellationToken).ConfigureAwait(false);
    }
}
