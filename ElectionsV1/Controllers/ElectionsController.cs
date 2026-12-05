using ElectionsV1.Models;
using ElectionsV1.Services;
using Microsoft.AspNetCore.Mvc;

namespace ElectionsV1.Controllers;

[ApiController]
[Route("api/elections")]
public sealed class ElectionsController(ElectionWindowService electionWindow) : ControllerBase
{
    [HttpGet("current")]
    public async Task<IActionResult> GetCurrent(CancellationToken cancellationToken)
    {
        Election? election = await electionWindow.GetCurrentOpenElectionAsync(cancellationToken);
        return Ok(election is null
            ? new { isOpen = false, message = "Voting is currently closed" }
            : new { isOpen = true, election });
    }
}
