using System.Security.Claims;
using JobMatchAI.Application.Services.Implementations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Controllers;

/// <summary>
/// The registrar's roster. Staff upload it as CSV; students and alumni can only read their own verification
/// status (never other people's records).
/// </summary>
[ApiController, Authorize, Route("api/academic-records"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("workflow")]
public class AcademicRecordsController(AcademicRecordService records) : ControllerBase
{
    public const long MaxFileBytes = 5 * 1024 * 1024;

    [HttpGet("summary"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<ActionResult<RosterSummary>> Summary(CancellationToken ct) => Ok(await records.SummaryAsync(ct));

    [HttpPost("import"), Authorize(Roles = "Admin,PlacementOfficer"), RequestSizeLimit(MaxFileBytes + 64 * 1024)]
    public async Task<ActionResult<RosterImportResult>> Import(IFormFile? file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { message = "Choose the registrar's CSV file." });
        if (file.Length > MaxFileBytes || !Path.GetExtension(file.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Upload a .csv file up to 5 MB." });
        await using var stream = file.OpenReadStream();
        return Ok(await records.ImportCsvAsync(stream, ct));
    }

    /// <summary>The signed-in student's or alumnus's own status.</summary>
    [HttpGet("me"), Authorize(Roles = "Student,Alumni")]
    public async Task<IActionResult> Me(CancellationToken ct) =>
        Ok(new { status = await records.StatusAsync(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!), ct) });
}
