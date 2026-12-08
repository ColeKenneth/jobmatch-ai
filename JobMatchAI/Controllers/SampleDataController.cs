using System.Security.Claims;
using JobMatchAI.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Controllers;

/// <summary>Staff add or remove the clearly marked sample records (see <see cref="SampleData"/>).</summary>
[ApiController, Authorize(Roles = "Admin,PlacementOfficer"), Route("api/sample-data"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("workflow")]
public class SampleDataController(SampleData sample) : ControllerBase
{
    private Guid Me => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<SampleDataStatus>> Status(CancellationToken ct) => Ok(await sample.StatusAsync(ct));

    [HttpPost]
    public async Task<IActionResult> Add(CancellationToken ct)
    {
        try { return Ok(await sample.AddAsync(Me, ct)); }
        catch (InvalidOperationException e) { return Conflict(new { message = e.Message }); }
    }

    [HttpDelete]
    public async Task<IActionResult> Remove(CancellationToken ct) => Ok(new { removedAccounts = await sample.RemoveAsync(Me, ct) });
}
