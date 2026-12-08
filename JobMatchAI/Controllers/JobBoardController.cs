using JobMatchAI.Application.DTOs;
using JobMatchAI.Application.Services.Implementations;
using JobMatchAI.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Controllers;

/// <summary>
/// Public job board: every published vacancy with its company and required skills in one call.
/// Published means active, before its deadline, approved by the Placement Office and from a verified employer.
/// </summary>
[ApiController, Route("api/jobboard"), AllowAnonymous]
public class JobBoardController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<JobBoardItem>>> Get(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await db.JobPostings.AsNoTracking()
            .Where(j => j.IsActive && (j.Deadline == null || j.Deadline > now)
                && db.JobApprovals.Any(a => a.JobId == j.Id && a.Approved)
                && db.EmployerVerifications.Any(v => v.EmployerId == j.EmployerId && v.Verified))
            .OrderByDescending(j => j.PostedDate)
            .Take(300)
            .Select(j => new
            {
                Job = j,
                Company = j.Employer!.CompanyName,
                j.Employer.Industry,
                Skills = j.RequiredSkills.Where(s => s.IsRequired).Select(s => new SkillRef(s.SkillId, s.Skill!.Name)).ToList()
            })
            .ToListAsync(ct);
        return Ok(rows.Select(r => new JobBoardItem(JobPostingService.MapToDto(r.Job), r.Company, r.Industry,
            r.Skills.OrderBy(s => s.Name).ToList())));
    }
}
