using JobMatchAI.Application.DTOs;
using JobMatchAI.Application.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using JobMatchAI.Infrastructure.Data;
using JobMatchAI.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MatchController(IMatchingEngineService matchingEngineService, AppDbContext db) : ControllerBase
{
    [HttpGet("evaluate")]
    [Authorize(Roles = "Admin,Student")]
    [ProducesResponseType(typeof(XaiExplanation), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<XaiExplanation>> EvaluateMatch(
        [FromQuery] Guid studentId,
        [FromQuery] Guid jobPostingId,
        CancellationToken ct)
    {
        if (User.IsInRole("Student") && !await db.Students.AnyAsync(s => s.Id == studentId && s.UserId == User.GetUserId(), ct))
            return Forbid();
        var explanation = await matchingEngineService.EvaluateMatchAsync(studentId, jobPostingId, ct);
        return Ok(explanation);
    }
    /// <summary>All published vacancies scored for the signed-in student or alumnus, best match first.</summary>
    [HttpGet("ranked")]
    [Authorize(Roles = "Student,Alumni")]
    public async Task<ActionResult<IReadOnlyList<RankedMatch>>> Ranked(CancellationToken ct) =>
        Ok(await matchingEngineService.RankForUserAsync(User.GetUserId(), ct));

    [HttpGet("alumni")]
    [Authorize(Roles = "Alumni")]
    public async Task<ActionResult<XaiExplanation>> EvaluateAlumni([FromQuery] Guid jobPostingId, CancellationToken ct)
    {
        return Ok(await matchingEngineService.EvaluateAlumniAsync(User.GetUserId(), jobPostingId, ct));
    }
}