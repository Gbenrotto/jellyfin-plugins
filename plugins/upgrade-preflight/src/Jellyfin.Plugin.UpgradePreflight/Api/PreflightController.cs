using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.UpgradePreflight.Compatibility;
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

    /// <summary>Gets the report for the saved target (cached; rebuilt if the target, server version, installed plugins or repositories changed).</summary>
    [HttpGet("Report")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<PreflightReport>> GetReport(CancellationToken cancellationToken)
    {
        return await _reports.GetCurrentAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds a fresh report. POST because it downloads repository manifests.</summary>
    /// <param name="target">Version to check: a line such as "13" or an exact version such as "12.4". Empty means the saved target.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPost("Report/Refresh")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PreflightReport>> Refresh([FromQuery] string? target, CancellationToken cancellationToken)
    {
        UpgradeTarget resolved;
        if (string.IsNullOrWhiteSpace(target))
        {
            resolved = _reports.ConfiguredTarget();
        }
        else if (!UpgradeTarget.TryParse(target, out var parsed))
        {
            return Problem(detail: "Target must be a Jellyfin version line such as 13 or 10.11, or an exact version such as 12.4.", statusCode: StatusCodes.Status400BadRequest);
        }
        else if (_reports.CheckTarget(parsed) is { } problem)
        {
            return Problem(detail: problem, statusCode: StatusCodes.Status400BadRequest);
        }
        else
        {
            resolved = parsed;
        }

        return await _reports.BuildAsync(resolved, cancellationToken).ConfigureAwait(false);
    }
}
