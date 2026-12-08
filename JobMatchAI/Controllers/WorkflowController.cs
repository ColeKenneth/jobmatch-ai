using JobMatchAI.Application.Services.Implementations;
using System.ComponentModel.DataAnnotations;
using JobMatchAI.Infrastructure.AI.Services;
using System.Security.Claims;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace JobMatchAI.Controllers;

[ApiController, Authorize, Route("api/workflow"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("workflow")]
public class WorkflowController(AppDbContext db, IAnonymizationService anonymization, JobMatchAI.Application.Services.Implementations.AcademicRecordService academicRecords) : ControllerBase
{
    Guid Me => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    bool Staff => User.IsInRole("Admin") || User.IsInRole("PlacementOfficer");
    void Audit(string action, Guid target) => db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = Me, Action = action, Target = target.ToString() });
    async Task<bool> CanRead(Conversation c) => (Staff && c.Kind == "Support") || c.OwnerUserId == Me || (c.EmployerUserId == Me && c.Kind == "Recruitment" && await db.Users.AnyAsync(x => x.Id == Me && x.IsActive));
    static readonly string[] Statuses = ["Submitted", "Under review", "Shortlisted", "Interview", "Offered", "Hired", "Rejected", "Withdrawn"];

    [HttpGet("company-verification/{id:guid}")]
    public async Task<IActionResult> CompanyVerification(Guid id)
    {
        if (!await db.Employers.AnyAsync(e => e.Id == id)) return NotFound();
        return Ok(new { Verified = await db.EmployerVerifications.AnyAsync(v => v.EmployerId == id && v.Verified) });
    }

    [HttpGet("applications")]
    public async Task<IActionResult> Applications()
    {
        var q = db.RecruitmentApplications.AsNoTracking().Where(a => !a.CoverNote.StartsWith("DEMO") || !db.Users.Any(u => u.Id == a.CandidateUserId && u.Email.EndsWith("@demo.example"))).AsQueryable();
        if (!Staff)
        {
            if (User.IsInRole("Employer"))
            {
                var jobs = db.JobPostings.Where(j => j.Employer!.UserId == Me).Select(j => j.Id);
                q = q.Where(a => jobs.Contains(a.JobId));
            }
            else
                q = q.Where(a => a.CandidateUserId == Me);
        }
        var rows = await q.OrderByDescending(a => a.UpdatedAt).Take(500).ToListAsync();
        var jobsById = await db.JobPostings.Where(j => rows.Select(a => a.JobId).Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.Title);
        var rowIds = rows.Select(a => (Guid?)a.Id).ToList();
        var threads = await db.Conversations.AsNoTracking().Where(c => rowIds.Contains(c.ApplicationId)).ToListAsync();
        // Employers see whether each applicant's academic details match the registrar's records.
        var verification = User.IsInRole("Employer") ? await academicRecords.StatusesAsync(rows.Select(a => a.CandidateUserId)) : new Dictionary<Guid, string>();
        return Ok(rows.Select(a => new { a.Id, a.JobId, JobTitle = jobsById.GetValueOrDefault(a.JobId, "Opportunity"), CandidateName = Staff ? "Private candidate" : a.CandidateName, CoverNote = Staff ? "" : a.CoverNote, ResumeText = Staff ? null : anonymization.ScrubPii(a.ResumeText), a.Status, a.CreatedAt, a.UpdatedAt, ConversationId = Staff ? null : threads.FirstOrDefault(t => t.ApplicationId == a.Id)?.Id, CandidateUserId = Staff ? (Guid?)null : a.CandidateUserId, AcademicStatus = verification.GetValueOrDefault(a.CandidateUserId) }));
    }
    [HttpPost("applications/{jobId:guid}"), Authorize(Roles = "Student,Alumni")]
    public async Task<IActionResult> Apply(Guid jobId, [FromBody] ApplicationInput input)
    {
        var job = await db.JobPostings.Include(j => j.Employer).SingleOrDefaultAsync(j => j.Id == jobId);
        if (job == null || !job.IsActive || job.Deadline <= DateTime.UtcNow || !await db.JobApprovals.AnyAsync(x => x.JobId == jobId && x.Approved) || !await db.EmployerVerifications.AnyAsync(x => x.EmployerId == job.EmployerId && x.Verified))
            return Conflict(new
            {
                message = "This job is not accepting applications."
            });
        var hasProfile = User.IsInRole("Student") ? await db.Students.AnyAsync(x => x.UserId == Me) : await db.Alumni.AnyAsync(x => x.UserId == Me);
        if (!hasProfile)
            return BadRequest(new
            {
                message = "Complete your candidate profile before applying."
            });
        if (await db.RecruitmentApplications.AnyAsync(x => x.JobId == jobId && x.CandidateUserId == Me))
            return Conflict(new
            {
                message = "An application already exists for this opportunity."
            });
        var account = await db.Users.SingleAsync(x => x.Id == Me);
        var app = new RecruitmentApplication { CandidateUserId = Me, JobId = jobId, CandidateName = account.FullName, CoverNote = input.CoverNote.Trim() };
        if (input.ShareResumeText)
        {
            app.ResumeText = User.IsInRole("Student") ? await db.Students.Where(x => x.UserId == Me).Select(x => x.ResumeText).SingleOrDefaultAsync() : await db.Alumni.Where(x => x.UserId == Me).Select(x => x.ResumeText).SingleOrDefaultAsync();
            app.ResumeText = anonymization.ScrubPii(app.ResumeText);
            if (string.IsNullOrWhiteSpace(app.ResumeText))
                return BadRequest(new
                {
                    message = "Upload your resume before choosing to share its text."
                });
        }
        var thread = new Conversation { OwnerUserId = Me, EmployerUserId = job.Employer!.UserId, ApplicationId = app.Id, Subject = job.Title, Kind = "Recruitment" };
        db.RecruitmentApplications.Add(app);
        db.Conversations.Add(thread);
        db.InboxMessages.Add(new InboxMessage { ConversationId = thread.Id, SenderUserId = Me, SenderName = account.FullName, Body = "Application submitted.\n\n" + app.CoverNote });
        Audit("Application submitted", app.Id);
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            await db.SaveChangesAsync();
            await db.JobPostings.Where(j => j.Id == jobId).ExecuteUpdateAsync(s => s.SetProperty(j => j.Applications, j => j.Applications + 1));
            await transaction.CommitAsync();
        }
        catch (DbUpdateException) { return Conflict(new { message = "Application could not be saved. Refresh to check for an existing submission." }); }
        return Ok(new
        {
            app.Id,
            ConversationId = thread.Id
        });
    }
    [HttpPost("applications/{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, [FromBody] StatusInput input)
    {
        var app = await db.RecruitmentApplications.SingleOrDefaultAsync(x => x.Id == id);
        if (app == null)
            return NotFound();
        var owner = await db.JobPostings.Where(x => x.Id == app.JobId).Select(x => x.Employer!.UserId).SingleAsync();
        var candidate = app.CandidateUserId == Me;
        if (!(User.IsInRole("Employer") && owner == Me) && !candidate)
            return Forbid();
        if (!Statuses.Contains(input.Status) || input.Status == "Submitted" || (candidate && input.Status != "Withdrawn") || (!candidate && input.Status == "Withdrawn"))
            return BadRequest();
        var allowed = new Dictionary<string, string[]> { ["Submitted"] = ["Under review", "Shortlisted", "Interview", "Rejected", "Withdrawn"], ["Under review"] = ["Shortlisted", "Interview", "Rejected", "Withdrawn"], ["Shortlisted"] = ["Interview", "Offered", "Rejected", "Withdrawn"], ["Interview"] = ["Offered", "Rejected", "Withdrawn"], ["Offered"] = ["Hired", "Rejected", "Withdrawn"], ["Hired"] = [], ["Rejected"] = [], ["Withdrawn"] = [] };
        if (!allowed.GetValueOrDefault(app.Status, []).Contains(input.Status))
            return Conflict(new
            {
                message = "This status transition is not available. Refresh the application."
            });
        app.Status = input.Status;
        app.UpdatedAt = DateTime.UtcNow;
        if (input.Status == "Hired")
        {
            var studentId = await db.Students.Where(x => x.UserId == app.CandidateUserId).Select(x => x.Id).FirstOrDefaultAsync();
            if (studentId != Guid.Empty)
            {
                var placement = await db.PlacementRecords.SingleOrDefaultAsync(x => x.StudentId == studentId && x.JobPostingId == app.JobId);
                if (placement == null)
                    db.PlacementRecords.Add(new PlacementRecord { StudentId = studentId, JobPostingId = app.JobId, PlacementDate = DateTime.UtcNow, PlacementStatus = JobMatchAI.Domain.Enums.PlacementStatus.Hired, Notes = "Recorded from the recruitment application workflow." });
                else
                {
                    placement.PlacementStatus = JobMatchAI.Domain.Enums.PlacementStatus.Hired;
                    placement.PlacementDate = DateTime.UtcNow;
                }
            }
        }
        var thread = await db.Conversations.SingleAsync(x => x.ApplicationId == id);
        thread.UpdatedAt = app.UpdatedAt;
        var account = await db.Users.SingleAsync(x => x.Id == Me);
        db.InboxMessages.Add(new InboxMessage { ConversationId = thread.Id, SenderUserId = Me, SenderName = account.FullName, Body = "Application status: " + input.Status + (string.IsNullOrWhiteSpace(input.Note) ? "" : "\n\n" + input.Note.Trim()) });
        Audit("Application status: " + input.Status, id);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new { message = "Another reviewer already changed this application. Refresh and try again." }); }
        return NoContent();
    }
    [HttpGet("inbox")]
    public async Task<IActionResult> Inbox()
    {
        var q = db.Conversations.AsNoTracking().AsQueryable();
        q = Staff ? q.Where(x => x.Kind == "Support")
            : q.Where(x => x.OwnerUserId == Me || x.EmployerUserId == Me);
        return Ok(await q.OrderByDescending(x => x.UpdatedAt).Take(500).ToListAsync());
    }
    [HttpGet("inbox/{id:guid}")]
    public async Task<IActionResult> Thread(Guid id)
    {
        var thread = await db.Conversations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (thread == null)
            return NotFound();
        if (!await CanRead(thread))
            return Forbid();
        return Ok(new
        {
            Conversation = thread,
            Messages = await db.InboxMessages.AsNoTracking().Where(x => x.ConversationId == id).OrderBy(x => x.CreatedAt).ToListAsync()
        });
    }
    [HttpPost("support")]
    public async Task<IActionResult> Support([FromBody] SupportInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.AiExcerpt) && !input.ShareAiExcerpt)
            return BadRequest(new
            {
                message = "Sharing selected AI context requires explicit consent."
            });
        var account = await db.Users.SingleAsync(x => x.Id == Me);
        var t = new Conversation { OwnerUserId = Me, Subject = input.Subject.Trim() };
        db.Conversations.Add(t);
        db.InboxMessages.Add(new InboxMessage { ConversationId = t.Id, SenderUserId = Me, SenderName = account.FullName, Body = input.Message.Trim() + (input.ShareAiExcerpt && !string.IsNullOrWhiteSpace(input.AiExcerpt) ? "\n\nUser-selected AI context:\n" + input.AiExcerpt.Trim() : "") });
        Audit("Placement support requested", t.Id);
        await db.SaveChangesAsync();
        return Ok(new
        {
            t.Id
        });
    }
    [HttpPost("inbox/{id:guid}")]
    public async Task<IActionResult> Reply(Guid id, [FromBody] ReplyInput input)
    {
        var t = await db.Conversations.SingleOrDefaultAsync(x => x.Id == id);
        if (t == null)
            return NotFound();
        if (!await CanRead(t))
            return Forbid();
        if (t.Status == "Resolved")
            return Conflict(new
            {
                message = "Reopen this support request before replying."
            });
        var account = await db.Users.SingleAsync(x => x.Id == Me);
        db.InboxMessages.Add(new InboxMessage { ConversationId = id, SenderUserId = Me, SenderName = account.FullName, Body = input.Message.Trim() });
        t.UpdatedAt = DateTime.UtcNow;
        Audit("Message sent", id);
        await db.SaveChangesAsync();
        return NoContent();
    }
    [HttpPost("inbox/{id:guid}/resolve"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Resolve(Guid id, [FromBody] ResolutionInput input)
    {
        var t = await db.Conversations.SingleOrDefaultAsync(x => x.Id == id);
        if (t == null)
            return NotFound();
        if (t.Kind != "Support")
            return BadRequest();
        t.Status = input.Resolved ? "Resolved" : "Open";
        t.UpdatedAt = DateTime.UtcNow;
        Audit("Support " + t.Status, id);
        await db.SaveChangesAsync();
        return NoContent();
    }
    [HttpGet("staff/operations"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> StaffOperations()
    {
        var students = await db.Students.AsNoTracking().Select(x => new { x.UserId, x.Program }).ToListAsync();
        var alumni = await db.Alumni.AsNoTracking().Select(x => new { x.UserId, x.Program }).ToListAsync();
        var candidates = students.Concat(alumni).GroupBy(x => x.UserId).Select(g => g.First()).ToList();
        var apps = await db.RecruitmentApplications.AsNoTracking().Select(x => new { x.CandidateUserId, x.Status, x.CreatedAt, x.UpdatedAt }).ToListAsync();
        var byUser = apps.ToLookup(x => x.CandidateUserId);
        var programs = candidates.GroupBy(x => string.IsNullOrWhiteSpace(x.Program) ? "Unspecified" : x.Program.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => { var rows = g.SelectMany(x => byUser[x.UserId]).ToList(); return new { Program = g.Key, Candidates = g.Count(), Applications = rows.Count, Hired = rows.Count(x => x.Status == "Hired") }; }).OrderBy(x => x.Program).ToList();
        var now = DateTime.UtcNow;
        var first = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var months = Enumerable.Range(0, 12).Select(i => first.AddMonths(i - 11)).Select(m => new { Month = m.ToString("yyyy-MM"), Applications = apps.Count(a => a.CreatedAt >= m && a.CreatedAt < m.AddMonths(1)), Hired = apps.Count(a => a.Status == "Hired" && a.UpdatedAt >= m && a.UpdatedAt < m.AddMonths(1)) }).ToList();
        return Ok(new { Programs = programs, Months = months,
            Credentials = await db.Certifications.AsNoTracking().OrderByDescending(x => x.DateIssued).Take(100).Select(x => new { x.Name, x.IssuingAuthority, x.DateIssued, x.ExpiryDate }).ToListAsync(),
            PendingEmployers = await db.Employers.CountAsync(e => !db.EmployerVerifications.Any(v => v.EmployerId == e.Id && v.Verified)),
            PendingJobs = await db.JobPostings.CountAsync(j => j.IsActive && !db.JobApprovals.Any(a => a.JobId == j.Id && a.Approved)),
            OpenSupport = await db.Conversations.CountAsync(x => x.Kind == "Support" && x.Status == "Open"),
            FeedReports = await db.FeedReports.CountAsync(x => !x.Resolved) });
    }
    [HttpGet("staff"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> StaffOverview()
    {
        var jobs = await db.JobPostings.Include(x => x.Employer).AsNoTracking().OrderByDescending(x => x.PostedDate).ToListAsync();
        var approvals = await db.JobApprovals.ToListAsync();
        var verified = await db.EmployerVerifications.ToListAsync();
        var employers = await db.Employers.AsNoTracking().ToListAsync();
        return Ok(new
        {
            Users = await db.Users.CountAsync(),
            Students = await db.Students.CountAsync(),
            Alumni = await db.Alumni.CountAsync(),
            Applications = await db.RecruitmentApplications.CountAsync(a => !a.CoverNote.StartsWith("DEMO") || !db.Users.Any(u => u.Id == a.CandidateUserId && u.Email.EndsWith("@demo.example"))),
            OpenSupport = await db.Conversations.CountAsync(x => x.Kind == "Support" && x.Status == "Open"),
            Jobs = jobs.Select(j => new { j.Id, j.Title, j.EmployerId, CompanyName = j.Employer?.CompanyName, j.IsActive, Approved = approvals.Any(a => a.JobId == j.Id && a.Approved) }),
            Employers = employers.Select(e => new { e.Id, e.CompanyName, e.Industry, Verified = verified.Any(v => v.EmployerId == e.Id && v.Verified) }),
            Audit = await db.WorkflowAudits.AsNoTracking().OrderByDescending(a => a.CreatedAt).Take(50).ToListAsync()
        });
    }
    [HttpPost("staff/employers/{id:guid}/verify"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Verify(Guid id, [FromBody] PublicationReviewInput input)
    {
        if (input.Resolved && !User.IsInRole("PlacementOfficer")) return Forbid();
        if (input.Resolved && !input.Reviewed) return BadRequest(new { message = "Confirm the employer identity review first." });
        if (!await db.Employers.AnyAsync(x => x.Id == id))
            return NotFound();
        var v = await db.EmployerVerifications.FindAsync(id);
        if (v == null)
        {
            v = new EmployerVerification { EmployerId = id };
            db.EmployerVerifications.Add(v);
        }
        v.Verified = input.Resolved;
        v.ReviewedBy = Me;
        v.ReviewedAt = DateTime.UtcNow;
        Audit(input.Resolved ? "Employer verified" : "Employer verification removed", id);
        await db.SaveChangesAsync();
        return NoContent();
    }
    [HttpPost("staff/jobs/{id:guid}/approve"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Approve(Guid id, [FromBody] PublicationReviewInput input)
    {
        if (input.Resolved && !User.IsInRole("PlacementOfficer")) return Forbid();
        if (input.Resolved && !input.Reviewed) return BadRequest(new { message = "Confirm the vacancy safety review first." });
        var job = await db.JobPostings.FindAsync(id);
        if (job == null)
            return NotFound();
        if (input.Resolved && !await db.EmployerVerifications.AnyAsync(x => x.EmployerId == job.EmployerId && x.Verified))
            return Conflict(new
            {
                message = "Verify the employer before approving a vacancy."
            });
        var a = await db.JobApprovals.FindAsync(id);
        if (a == null)
        {
            a = new JobApproval { JobId = id };
            db.JobApprovals.Add(a);
        }
        a.Approved = input.Resolved;
        a.Note = input.Resolved ? "Approved" : "Publication withheld";
        a.ReviewedBy = Me;
        a.ReviewedAt = DateTime.UtcNow;
        Audit(a.Note, id);
        await db.SaveChangesAsync();
        return NoContent();
    }
    [HttpPost("staff/users/{id:guid}/state"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> AccountState(Guid id, [FromBody] ResolutionInput input)
    {
        var target = await db.Users.FindAsync(id);
        if (target == null)
            return NotFound();
        if (id == Me)
            return Conflict(new
            {
                message = "You cannot change your own active status here."
            });
        if (!input.Resolved && target.Role == JobMatchAI.Domain.Enums.UserRole.Admin && await db.Users.CountAsync(x => x.Role == JobMatchAI.Domain.Enums.UserRole.Admin && x.IsActive) <= 1)
            return Conflict(new
            {
                message = "Keep at least one active administrator."
            });
        target.IsActive = input.Resolved;
        target.UpdatedAt = DateTime.UtcNow;
        Audit(input.Resolved ? "Account activated" : "Account deactivated", id);
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// A candidate's profile. The candidate can always see it; an employer only when the candidate applied to one
    /// of its vacancies (GWA is left out for employers). Staff do not read candidate profiles here.
    /// </summary>
    [HttpGet("candidates/{userId:guid}/profile"), Authorize(Roles = "Student,Alumni,Employer")]
    public async Task<IActionResult> CandidateProfile(Guid userId, CancellationToken ct)
    {
        var self = userId == Me;
        var applications = new List<JobMatchAI.Application.DTOs.CandidateApplicationView>();
        if (!self)
        {
            if (!User.IsInRole("Employer"))
                return Forbid();
            var ownJobs = db.JobPostings.Where(j => j.Employer!.UserId == Me);
            applications = await db.RecruitmentApplications.AsNoTracking()
                .Where(a => a.CandidateUserId == userId && ownJobs.Any(j => j.Id == a.JobId))
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => new JobMatchAI.Application.DTOs.CandidateApplicationView(a.Id, ownJobs.Where(j => j.Id == a.JobId).Select(j => j.Title).First(), a.Status, a.CreatedAt))
                .ToListAsync(ct);
            if (applications.Count == 0)
                return NotFound();
        }
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user == null)
            return NotFound();
        if (user.Role == JobMatchAI.Domain.Enums.UserRole.Student)
        {
            var student = await db.Students.AsNoTracking().Include(s => s.StudentSkills).ThenInclude(s => s.Skill).SingleOrDefaultAsync(s => s.UserId == userId, ct);
            if (student == null)
                return self ? NotFound() : Ok(EmptyProfile(user, "Student", applications));
            var now = DateTime.UtcNow;
            var certifications = await db.Certifications.AsNoTracking().Where(c => c.StudentId == student.Id)
                .OrderByDescending(c => c.DateIssued)
                .Select(c => new JobMatchAI.Application.DTOs.CandidateCertificationView(c.Name, c.IssuingAuthority, c.DateIssued, c.ExpiryDate)).ToListAsync(ct);
            return Ok(new JobMatchAI.Application.DTOs.CandidateProfileView(user.Id, user.FullName, "Student", student.Program,
                $"{(student.YearLevel == JobMatchAI.Domain.Enums.YearLevel.Graduating ? "Graduating student" : "Student")} · World Citi Colleges", null,
                student.YearLevel.ToString(), student.GraduationDate?.Year, self ? student.Gwa : null,
                student.StudentSkills.OrderByDescending(s => s.ProficiencyLevel).ThenBy(s => s.Skill!.Name)
                    .Select(s => new JobMatchAI.Application.DTOs.CandidateSkillView(s.Skill!.Name, s.YearsOfExperience, s.ProficiencyLevel)).ToList(),
                certifications, [], !string.IsNullOrWhiteSpace(student.ResumeText), applications, await academicRecords.StatusAsync(userId, ct)));
        }
        if (user.Role == JobMatchAI.Domain.Enums.UserRole.Alumni)
        {
            var alumni = await db.Alumni.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct);
            if (alumni == null)
                return self ? NotFound() : Ok(EmptyProfile(user, "Alumni", applications));
            var experience = await db.EmploymentHistories.AsNoTracking().Where(e => e.AlumniId == alumni.Id)
                .OrderByDescending(e => e.IsCurrent).ThenByDescending(e => e.StartDate)
                .Select(e => new JobMatchAI.Application.DTOs.CandidateExperienceView(e.CompanyName, e.Position, e.StartDate, e.EndDate, e.IsCurrent, e.Responsibilities)).ToListAsync(ct);
            // Alumni skills are the catalog skills named in their summary or resume, as used for matching.
            var text = (alumni.SkillsSummary ?? "") + "\n" + (alumni.ResumeText ?? "");
            var catalog = await db.Skills.AsNoTracking().Select(s => s.Name).ToListAsync(ct);
            var skills = (self ? ResumeSkillDiscovery.Discover(alumni.ResumeText ?? "", catalog).Concat(catalog).Distinct(StringComparer.OrdinalIgnoreCase) : catalog.AsEnumerable())
                .Where(name => !string.IsNullOrWhiteSpace(name) && System.Text.RegularExpressions.Regex.IsMatch(text,
                    $@"(?<![\p{{L}}\p{{N}}_]){System.Text.RegularExpressions.Regex.Escape(name.Trim())}(?![\p{{L}}\p{{N}}_])",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                .OrderBy(name => name).Select(name => new JobMatchAI.Application.DTOs.CandidateSkillView(name, null, null)).ToList();
            var headline = !string.IsNullOrWhiteSpace(alumni.CurrentPosition)
                ? alumni.CurrentPosition + (string.IsNullOrWhiteSpace(alumni.CurrentEmployer) ? "" : " at " + alumni.CurrentEmployer)
                : $"WCC alumnus · Class of {alumni.GraduationDate.Year}";
            return Ok(new JobMatchAI.Application.DTOs.CandidateProfileView(user.Id, user.FullName, "Alumni", alumni.Program, headline, alumni.SkillsSummary,
                null, alumni.GraduationDate.Year, null, skills, [], experience, !string.IsNullOrWhiteSpace(alumni.ResumeText), applications, await academicRecords.StatusAsync(userId, ct)));
        }
        return NotFound();
    }

    private static JobMatchAI.Application.DTOs.CandidateProfileView EmptyProfile(User user, string role, List<JobMatchAI.Application.DTOs.CandidateApplicationView> applications) =>
        new(user.Id, user.FullName, role, "", null, null, null, null, null, [], [], [], false, applications);

    /// <summary>The signed-in employer's own review status: company verification and published vacancies.</summary>
    [HttpGet("employer/status"), Authorize(Roles = "Employer")]
    public async Task<IActionResult> EmployerStatus()
    {
        var employer = await db.Employers.AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Me);
        if (employer == null)
            return NotFound();
        var verified = await db.EmployerVerifications.AnyAsync(v => v.EmployerId == employer.Id && v.Verified);
        var approved = await db.JobApprovals.Where(a => a.Approved && db.JobPostings.Any(j => j.Id == a.JobId && j.EmployerId == employer.Id))
            .Select(a => a.JobId).ToListAsync();
        return Ok(new { Verified = verified, ApprovedJobIds = approved });
    }

    [HttpGet("alumni/resume"), Authorize(Roles = "Alumni")]
    public async Task<IActionResult> AlumniResume()
    {
        var profile = await db.Alumni.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == Me);
        return profile == null ? NotFound() : Ok(new
        {
            profile.ResumeFilePath,
            profile.ResumeText
        });
    }
    [HttpPost("alumni/resume"), Authorize(Roles = "Alumni"), RequestSizeLimit(31 * 1024 * 1024)]
    public async Task<IActionResult> UploadAlumniResume(IFormFile? file, [FromServices] JobMatchAI.Application.Services.Interfaces.IResumeParserService parser, CancellationToken ct, [FromForm] bool useAi = false)
    {
        var profile = await db.Alumni.SingleOrDefaultAsync(x => x.UserId == Me);
        if (profile == null)
            return BadRequest(new
            {
                message = "Complete your alumni profile first."
            });
        if (file == null || file.Length == 0 || file.Length > 30L * 1024 * 1024 || !new[] { ".pdf", ".docx" }.Contains(Path.GetExtension(file.FileName).ToLowerInvariant()))
            return BadRequest(new
            {
                message = "Choose a text-based PDF or DOCX up to 30 MB."
            });
        try
        {
            await using var stream = file.OpenReadStream();
            var text = await parser.ExtractTextAsync(stream, file.FileName);
            if (string.IsNullOrWhiteSpace(text) || text.Length > 100000)
                return BadRequest(new
                {
                    message = "The resume must contain readable text, up to 100,000 characters."
                });
            var ai = await ResumeUploadAnalysis.TrySkillsAsync(HttpContext, text, useAi, ct);
            var catalog = await db.Skills.Select(x => x.Name).ToListAsync(ct);
            var discovered = ResumeSkillDiscovery.Discover(text, catalog, ai);
            if (string.IsNullOrWhiteSpace(profile.SkillsSummary) && discovered.Length > 0)
                profile.SkillsSummary = string.Join(", ", discovered.TakeWhile((_, i) => string.Join(", ", discovered.Take(i + 1)).Length <= 2000));
            profile.ResumeFilePath = "Resume" + Path.GetExtension(file.FileName).ToLowerInvariant();
            profile.ResumeText = text;
            Audit("Alumni resume text updated", profile.Id);
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (Exception e) when (e is not OperationCanceledException) { return BadRequest(new { message = "Unable to read this resume. Try a readable PDF or DOCX." }); }
    }

}
public record ApplicationInput([Required, StringLength(4000, MinimumLength = 10)] string CoverNote, bool ShareResumeText = false);
public record StatusInput([Required, StringLength(30)] string Status, [StringLength(2000)] string? Note);
public record ReplyInput([Required, StringLength(4000, MinimumLength = 1)] string Message);
public record SupportInput([Required, StringLength(150, MinimumLength = 3)] string Subject, [Required, StringLength(4000, MinimumLength = 10)] string Message, [StringLength(6000)] string? AiExcerpt, bool ShareAiExcerpt);
public record ResolutionInput(bool Resolved);

public record PublicationReviewInput(bool Resolved, bool Reviewed);
