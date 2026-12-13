using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CanTheyWatch.Reporting;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CanTheyWatch.Api;

/// <summary>
/// Admin-only endpoints. The policy is on the class, so every endpoint here needs an
/// administrator. A report shows what another person can and cannot see, so none is
/// open to ordinary users, including the user being checked.
/// </summary>
[ApiController]
[Route("CanTheyWatch")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces("application/json")]
public class CanTheyWatchController : ControllerBase
{
    private readonly ReadinessService _service;

    /// <summary>Initializes a new instance of the <see cref="CanTheyWatchController"/> class.</summary>
    public CanTheyWatchController(ReadinessService service)
    {
        _service = service;
    }

    /// <summary>Lists the playlists, collections and series that can be checked.</summary>
    [HttpGet("Lists")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<ListChoice>> GetLists() => Ok(_service.ListChoices());

    /// <summary>Gets the last saved report for a list and user. Report is null if none has been built yet.</summary>
    /// <param name="listId">Playlist, collection or series id.</param>
    /// <param name="userId">User id.</param>
    [HttpGet("Report")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<SavedReport> GetReport([FromQuery] Guid listId, [FromQuery] Guid userId)
    {
        if (listId == Guid.Empty || userId == Guid.Empty)
        {
            return Problem(detail: "Both listId and userId are required.", statusCode: StatusCodes.Status400BadRequest);
        }

        // Always 200 with a wrapper: an empty 204 body breaks JSON clients.
        return Ok(new SavedReport(_service.GetSaved(listId, userId)));
    }

    /// <summary>Builds a fresh report and saves it. POST because it does work.</summary>
    /// <param name="listId">Playlist, collection or series id.</param>
    /// <param name="userId">User id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPost("Report/Run")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReadinessReport>> Run([FromQuery] Guid listId, [FromQuery] Guid userId, CancellationToken cancellationToken)
    {
        if (listId == Guid.Empty || userId == Guid.Empty)
        {
            return Problem(detail: "Both listId and userId are required.", statusCode: StatusCodes.Status400BadRequest);
        }

        var (report, problem) = await _service.RunAsync(listId, userId, cancellationToken).ConfigureAwait(false);
        return problem switch
        {
            RunProblem.ListNotFound => Problem(detail: "No playlist, collection or series has that id.", statusCode: StatusCodes.Status404NotFound),
            RunProblem.UserNotFound => Problem(detail: "No user has that id.", statusCode: StatusCodes.Status404NotFound),
            _ => Ok(report)
        };
    }
}

/// <summary>The saved report, or null when none has been built yet.</summary>
/// <param name="Report">The report.</param>
public sealed record SavedReport(ReadinessReport? Report);
