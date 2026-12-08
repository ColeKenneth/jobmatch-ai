using JobMatchAI.Application.DTOs;
using JobMatchAI.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
namespace JobMatchAI.Middleware;

// Enforce resource ownership on the existing API routes, not just in Razor forms.
public sealed class OwnershipFilter(AppDbContext db) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext c, ActionExecutionDelegate next)
    {
        var name = c.RouteData.Values["controller"]?.ToString() ?? "";
        var action = c.RouteData.Values["action"]?.ToString() ?? "";
        var user = c.HttpContext.User;
        var staff = user.IsInRole("Admin") || user.IsInRole("PlacementOfficer");
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var uid);
        var write = !HttpMethods.IsGet(c.HttpContext.Request.Method);
        object? Value(string key) => c.ActionArguments.TryGetValue(key, out var value) ? value : null;
        Guid Arg(string key) => c.ActionArguments.TryGetValue(key, out var v) && v is Guid id ? id : Guid.Empty;
        var id = Arg("id");
        var allowed = true;
        if (name == "Users" && uid != Guid.Empty)
        {
            if (!staff && action == "GetById" && id != uid)
                allowed = false;
            if (action == "UpdateMe" && Value("dto") is UserDto dto)
            {
                var current = await db.Users.FindAsync(uid);
                if (current == null)
                    allowed = false;
                else
                    c.ActionArguments["dto"] = dto with
                    {
                        Id = uid,
                        Role = current.Role,
                        IsActive = current.IsActive,
                        CreatedAt = current.CreatedAt
                    };
            }
            if (action is "Deactivate" or "Delete" or "Update")
            {
                if (id == uid)
                    allowed = false;
                var target = await db.Users.FindAsync(id);
                if (target?.Role == JobMatchAI.Domain.Enums.UserRole.Admin && await db.Users.CountAsync(x => x.Role == JobMatchAI.Domain.Enums.UserRole.Admin && x.IsActive) <= 1)
                    allowed = false;
            }
        }
        if (!staff && uid != Guid.Empty)
        {
            if (name is "Students" or "Alumni")
            {
                if (Arg("userId") != Guid.Empty && Arg("userId") != uid)
                    allowed = false;
                if (id != Guid.Empty)
                    allowed = name == "Students" ? await db.Students.AnyAsync(x => x.Id == id && x.UserId == uid) : await db.Alumni.AnyAsync(x => x.Id == id && x.UserId == uid);
                if (action == "GetByStudentNumber")
                {
                    var number = Value("studentIdNumber")?.ToString();
                    allowed = await db.Students.AnyAsync(x => x.StudentIdNumber == number && x.UserId == uid);
                }
                if (write && Value("dto") is StudentDto s && s.UserId != uid)
                    allowed = false;
                if (write && Value("dto") is AlumniDto a && a.UserId != uid)
                    allowed = false;
            }
            if (name is "StudentSkills" or "Certifications" or "Internships" or "MatchResults" or "Placements")
            {
                var sid = Arg("studentId");
                if (sid != Guid.Empty && !await db.Students.AnyAsync(x => x.Id == sid && x.UserId == uid))
                    allowed = false;
                if (id != Guid.Empty)
                {
                    var owner = name switch
                    {
                        "StudentSkills" => await db.StudentSkills.Where(x => x.Id == id).Select(x => x.StudentId).FirstOrDefaultAsync(),
                        "Certifications" => await db.Certifications.Where(x => x.Id == id).Select(x => x.StudentId).FirstOrDefaultAsync(),
                        "Internships" => await db.Internships.Where(x => x.Id == id).Select(x => x.StudentId).FirstOrDefaultAsync(),
                        "MatchResults" => await db.MatchResults.Where(x => x.Id == id).Select(x => x.StudentId).FirstOrDefaultAsync(),
                        _ => await db.PlacementRecords.Where(x => x.Id == id).Select(x => x.StudentId).FirstOrDefaultAsync()
                    };
                    if (!await db.Students.AnyAsync(x => x.Id == owner && x.UserId == uid))
                        allowed = false;
                }
                if (action is "GetByStatus" or "Create" or "Update" or "Delete" or "UpdateStatus" && name == "Placements")
                    allowed = false;
                if (Value("dto") is StudentSkillDto ss && !await db.Students.AnyAsync(x => x.Id == ss.StudentId && x.UserId == uid))
                    allowed = false;
                if (Value("dto") is CertificationDto cert && !await db.Students.AnyAsync(x => x.Id == cert.StudentId && x.UserId == uid))
                    allowed = false;
                if (Value("dto") is InternshipDto internship && !await db.Students.AnyAsync(x => x.Id == internship.StudentId && x.UserId == uid))
                    allowed = false;
                var jobId = Arg("jobPostingId");
                if (jobId != Guid.Empty)
                {
                    var ownsJob = await db.JobPostings.AnyAsync(x => x.Id == jobId && x.Employer!.UserId == uid);
                    allowed = sid != Guid.Empty ? allowed || ownsJob : ownsJob;
                }
            }
            if (name == "Employers" && write)
            {
                if (id != Guid.Empty && !await db.Employers.AnyAsync(x => x.Id == id && x.UserId == uid))
                    allowed = false;
                if (Value("dto") is EmployerDto e && e.UserId != uid)
                    allowed = false;
            }
            if (name == "JobPostings" && write && action is not "IncrementViews")
            {
                if (action == "IncrementApplications")
                    allowed = false;
                if (id != Guid.Empty && !await db.JobPostings.AnyAsync(x => x.Id == id && x.Employer!.UserId == uid))
                    allowed = false;
                if (Value("dto") is JobPostingDto j && !await db.Employers.AnyAsync(x => x.Id == j.EmployerId && x.UserId == uid))
                    allowed = false;
            }
            if (name == "JobSkills" && write)
            {
                var jid = Arg("jobPostingId");
                if (jid == Guid.Empty && Value("dto") is JobSkillDto js)
                    jid = js.JobPostingId;
                if (id != Guid.Empty)
                    jid = await db.JobSkills.Where(x => x.Id == id).Select(x => x.JobPostingId).FirstOrDefaultAsync();
                allowed = await db.JobPostings.AnyAsync(x => x.Id == jid && x.Employer!.UserId == uid);
            }
            if (name == "EmploymentHistories")
            {
                var aid = Arg("alumniId");
                if (aid == Guid.Empty && Value("dto") is EmploymentHistoryDto eh)
                    aid = eh.AlumniId;
                if (id != Guid.Empty)
                    aid = await db.EmploymentHistories.Where(x => x.Id == id).Select(x => x.AlumniId).FirstOrDefaultAsync();
                allowed = await db.Alumni.AnyAsync(x => x.Id == aid && x.UserId == uid);
            }
        }
        if (name == "MatchResults" && write && !user.IsInRole("Admin"))
            allowed = false;
        if (name == "JobPostings" && action == "IncrementApplications")
            allowed = false; // Application transactions own this count.
        if (!allowed)
        {
            c.Result = new ForbidResult();
            return;
        }
        if (name == "JobSkills" && !write && !staff)
        {
            var jobId = Arg("jobPostingId");
            if (jobId == Guid.Empty)
                jobId = await db.JobSkills.Where(x => x.Id == id).Select(x => x.JobPostingId).FirstOrDefaultAsync();
            var visible = await db.JobPostings.AnyAsync(j => j.Id == jobId && (
                (uid != Guid.Empty && j.Employer!.UserId == uid) ||
                (j.IsActive && (j.Deadline == null || j.Deadline > DateTime.UtcNow) &&
                db.JobApprovals.Any(a => a.JobId == j.Id && a.Approved) &&
                db.EmployerVerifications.Any(v => v.EmployerId == j.EmployerId && v.Verified))));
            if (!visible)
            {
                c.Result = new NotFoundResult();
                return;
            }
        }
        var resetsReview = write && action == "Update" && (name is "JobPostings" or "Employers");
        await using var reviewTransaction = resetsReview ? await db.Database.BeginTransactionAsync() : null;
        var executed = await next();
        if (resetsReview && executed.Exception == null && executed.Result is StatusCodeResult status && status.StatusCode < 400)
        {
            if (name == "JobPostings")
            {
                var approval = await db.JobApprovals.FindAsync(id);
                if (approval != null)
                {
                    approval.Approved = false;
                    approval.Note = "Edited listing requires a new review";
                }
            }
            else
            {
                var verification = await db.EmployerVerifications.FindAsync(id);
                if (verification != null)
                    verification.Verified = false;
            }
            db.WorkflowAudits.Add(new JobMatchAI.Domain.Entities.WorkflowAudit { ActorUserId = uid, Action = name == "Employers" ? "Company updated; verification required" : "Vacancy updated; review required", Target = id.ToString() });
            await db.SaveChangesAsync();
            await reviewTransaction!.CommitAsync();
        }
        if (name == "JobPostings" && !write && !staff && executed.Result is ObjectResult result)
        {
            var approved = await db.JobApprovals.Where(x => x.Approved).Select(x => x.JobId).ToListAsync();
            var verified = await db.EmployerVerifications.Where(x => x.Verified).Select(x => x.EmployerId).ToListAsync();
            bool Visible(JobPostingDto j) => (j.IsActive && (j.Deadline == null || j.Deadline.Value > DateTime.UtcNow) && approved.Contains(j.Id) && verified.Contains(j.EmployerId));
            var own = uid == Guid.Empty ? Guid.Empty : await db.Employers.Where(x => x.UserId == uid).Select(x => x.Id).FirstOrDefaultAsync();
            if (result.Value is IEnumerable<JobPostingDto> jobs)
                result.Value = jobs.Where(j => Visible(j) || (own != Guid.Empty && j.EmployerId == own)).ToList();
            if (result.Value is JobPostingDto job && !Visible(job) && !(own != Guid.Empty && job.EmployerId == own))
                executed.Result = new NotFoundResult();
        }
    }
}
