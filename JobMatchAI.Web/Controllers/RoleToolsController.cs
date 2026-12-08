using System.Security.Claims;
using System.Text;
using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

[Authorize]
public class RoleToolsController(CareerApi api, PrivateResumeStore archive) : Controller
{
    private void Portal(string title)
    {
        ViewData["Portal"] = true;
        ViewData["Title"] = title;
    }
    [HttpGet("/portal/resume/download"), Authorize(Roles = "Student,Alumni")]
    public IActionResult DownloadResume()
    {
        var file = archive.Get(api.UserId);
        if (file == null)
        {
            TempData["Error"] = "No original document has been archived yet. Upload your resume again to enable downloading.";
            return LocalRedirect(User.IsInRole("Alumni") ? "/portal/alumni-resume" : "/portal/resume");
        }
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Value.Bytes, file.Value.Type, file.Value.Name);
    }
    [HttpGet("/portal/resume/preview"), Authorize(Roles = "Student,Alumni")]
    public IActionResult PreviewResume()
    {
        var file = archive.Get(api.UserId);
        if (file == null || file.Value.Type != "application/pdf") return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Value.Bytes, "application/pdf");
    }
    [HttpGet("/portal/account")]
    public async Task<IActionResult> Account()
    {
        Portal("Account settings");
        try
        {
            var u = await api.Get<UserDto>("api/Users/me");
            return View(new AccountDetailsForm { FirstName = u?.FirstName ?? "", MiddleName = u?.MiddleName, LastName = u?.LastName ?? "", Email = u?.Email });
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(new AccountDetailsForm()); }
    }
    [HttpPost("/portal/account")]
    public async Task<IActionResult> Account(AccountDetailsForm input)
    {
        Portal("Account settings");
        if (!ModelState.IsValid)
            return View(input);
        try
        {
            var current = await api.Get<UserDto>("api/Users/me") ?? throw new CareerException("Sign in again to review your account.");
            var update = current with
            {
                FirstName = input.FirstName.Trim(),
                MiddleName = input.MiddleName?.Trim(),
                LastName = input.LastName.Trim()
            };
            await api.Save<object>(HttpMethod.Put, "api/Users/me", update);
            var auth = await HttpContext.AuthenticateAsync();
            var identity = new ClaimsIdentity(User.Claims.Where(c => c.Type != ClaimTypes.Name), CookieAuthenticationDefaults.AuthenticationScheme);
            identity.AddClaim(new Claim(ClaimTypes.Name, update.FullName));
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), auth.Properties);
            TempData["Success"] = "Account name saved.";
            return RedirectToAction(nameof(Account));
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(input); }
    }
    [HttpGet("/portal/manage-jobs/{id:guid}/edit"), Authorize(Roles = "Employer")]
    public async Task<IActionResult> EditJob(Guid id)
    {
        Portal("Edit opportunity");
        try
        {
            var job = await OwnJob(id);
            if (job == null)
                return Forbid();
            var required = (await api.JobSkills(id)).Where(link => link.IsRequired).Select(link => link.SkillId).ToHashSet();
            ViewData["Criteria"] = new VacancyCriteriaForm(VacancyCriteria.Parse(job.Requirements), await api.SkillCatalog(), required);
            return View(job);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return LocalRedirect("/portal/manage-jobs"); }
    }
    private async Task<JobPostingDto?> OwnJob(Guid id)
    {
        var company = await api.Get<EmployerDto>($"api/Employers/user/{api.UserId}") ?? throw new CareerException("Complete your company profile first.");
        return (await api.Get<List<JobPostingDto>>($"api/JobPostings/employer/{company.Id}") ?? []).FirstOrDefault(j => j.Id == id);
    }
    [HttpPost("/portal/manage-jobs/{id:guid}/edit"), Authorize(Roles = "Employer")]
    public async Task<IActionResult> EditJob(Guid id, JobPostingDto input, VacancyFormInput criteria)
    {
        Portal("Edit opportunity");
        if (input.Deadline?.Date < DeadlineRules.PhilippineToday)
            ModelState.AddModelError("Deadline", "Choose today or a later deadline in Philippine time.");
        if (input.MinSalary.HasValue && input.MaxSalary < input.MinSalary)
            ModelState.AddModelError("MaxSalary", "Maximum salary must be at least the minimum.");
        var catalog = new List<SkillDto>();
        var job = input with { Id = id };
        IActionResult Redisplay()
        {
            ViewData["Criteria"] = new VacancyCriteriaForm(VacancyCriteria.Parse(job.Requirements), catalog, criteria.RequiredSkillIds.ToHashSet());
            return View(job);
        }
        try
        {
            var current = await OwnJob(id);
            if (current == null)
                return Forbid();
            catalog = await api.SkillCatalog();
            var (applied, skills) = criteria.Apply(input, catalog, ModelState);
            job = applied with { Id = id };
            if (!ModelState.IsValid)
                return Redisplay();
            await api.Save<object>(HttpMethod.Put, $"api/JobPostings/{id}", job with
            {
                EmployerId = current.EmployerId,
                PostedDate = current.PostedDate,
                IsActive = current.IsActive,
                Views = current.Views,
                Applications = current.Applications,
                Deadline = DeadlineRules.EndOfPhilippineDayUtc(input.Deadline)
            });
            try
            {
                await api.SyncRequiredSkills(id, skills);
            }
            catch (CareerException e)
            {
                TempData["Error"] = $"The opportunity details were saved, but its required skills were not all updated. {e.Message} Open Edit details to review them.";
                return LocalRedirect("/portal/manage-jobs");
            }
            TempData["Success"] = "Opportunity updated. Staff approval is required before publication.";
            return LocalRedirect("/portal/manage-jobs");
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return Redisplay(); }
    }
    [HttpPost("/portal/skills/{id:guid}/edit"), Authorize(Roles = "Student")]
    public async Task<IActionResult> EditSkill(Guid id, int proficiencyLevel, int? yearsOfExperience)
    {
        try
        {
            var student = await api.OwnStudent() ?? throw new CareerException("Complete your student profile first.");
            var entry = (await api.Get<List<StudentSkillDto>>($"api/StudentSkills/student/{student.Id}") ?? []).FirstOrDefault(x => x.Id == id);
            if (entry == null)
                return Forbid();
            if (proficiencyLevel is < 1 or > 5 || yearsOfExperience is < 0 or > 50)
                throw new CareerException("Use proficiency 1–5 and experience 0–50 years.");
            await api.Save<object>(HttpMethod.Put, $"api/StudentSkills/{id}", entry with
            {
                ProficiencyLevel = proficiencyLevel,
                YearsOfExperience = yearsOfExperience
            });
            TempData["Success"] = "Skill updated.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return LocalRedirect("/portal/skills");
    }
    [HttpPost("/portal/skills/{id:guid}/remove"), Authorize(Roles = "Student")]
    public async Task<IActionResult> RemoveSkill(Guid id) => await RemoveStudentRecord(id, "StudentSkills");
    [HttpPost("/portal/certifications/{id:guid}/remove"), Authorize(Roles = "Student")]
    public async Task<IActionResult> RemoveCertification(Guid id) => await RemoveStudentRecord(id, "Certifications");
    private async Task<IActionResult> RemoveStudentRecord(Guid id, string resource)
    {
        try
        {
            var student = await api.OwnStudent() ?? throw new CareerException("Complete your student profile first.");
            bool own = resource == "StudentSkills" ? (await api.Get<List<StudentSkillDto>>($"api/StudentSkills/student/{student.Id}") ?? []).Any(x => x.Id == id) : (await api.Get<List<CertificationDto>>($"api/Certifications/student/{student.Id}") ?? []).Any(x => x.Id == id);
            if (!own)
                return Forbid();
            await api.Delete($"api/{resource}/{id}");
            TempData["Success"] = "Record removed.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return LocalRedirect("/portal/skills");
    }
    [HttpGet("/portal/employment"), Authorize(Roles = "Alumni")]
    public async Task<IActionResult> Employment(Guid? edit)
    {
        Portal("Employment history");
        try
        {
            var alumni = await OwnAlumni();
            var rows = await api.Get<List<EmploymentHistoryDto>>($"api/EmploymentHistories/alumni/{alumni.Id}") ?? [];
            var form = edit.HasValue ? rows.FirstOrDefault(x => x.Id == edit) : new EmploymentHistoryDto();
            if (form == null)
                return Forbid();
            return View(new EmploymentPageModel { Form = form, Records = rows });
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return LocalRedirect("/portal/alumni"); }
    }
    private async Task<AlumniDto> OwnAlumni() => await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}") ?? throw new CareerException("Complete your alumni profile first.");
    [HttpPost("/portal/employment"), Authorize(Roles = "Alumni")]
    public async Task<IActionResult> Employment(EmploymentHistoryDto input)
    {
        Portal("Employment history");
        var rows = new List<EmploymentHistoryDto>();
        if (input.Responsibilities?.Length > 4000)
            ModelState.AddModelError("Responsibilities", "Keep responsibilities within 4,000 characters.");
        if (input.StartDate == default || input.StartDate > DateOnly.FromDateTime(DeadlineRules.PhilippineToday) || (!input.IsCurrent && input.EndDate.HasValue && input.EndDate < input.StartDate))
            ModelState.AddModelError("StartDate", "Check your start and end dates.");
        try
        {
            var alumni = await OwnAlumni();
            rows = await api.Get<List<EmploymentHistoryDto>>($"api/EmploymentHistories/alumni/{alumni.Id}") ?? [];
            if (input.Id != Guid.Empty && !rows.Any(x => x.Id == input.Id))
                return Forbid();
            if (!ModelState.IsValid)
                return View(new EmploymentPageModel { Form = input, Records = rows });
            await api.Save<object>(input.Id == Guid.Empty ? HttpMethod.Post : HttpMethod.Put, input.Id == Guid.Empty ? $"api/EmploymentHistories/alumni/{alumni.Id}" : $"api/EmploymentHistories/{input.Id}", input with
            {
                AlumniId = alumni.Id,
                EndDate = input.IsCurrent ? null : input.EndDate
            });
            TempData["Success"] = "Employment record saved.";
            return RedirectToAction(nameof(Employment));
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(new EmploymentPageModel { Form = input, Records = rows }); }
    }
    [HttpPost("/portal/employment/{id:guid}/remove"), Authorize(Roles = "Alumni")]
    public async Task<IActionResult> RemoveEmployment(Guid id)
    {
        try
        {
            var alumni = await OwnAlumni();
            var rows = await api.Get<List<EmploymentHistoryDto>>($"api/EmploymentHistories/alumni/{alumni.Id}") ?? [];
            if (!rows.Any(x => x.Id == id))
                return Forbid();
            await api.Delete($"api/EmploymentHistories/{id}");
            TempData["Success"] = "Employment record removed.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Employment));
    }
    [HttpGet("/staff/reports"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Reports()
    {
        Portal("Recruitment report");
        try
        {
            return View(await api.Get<List<ApplicationRow>>("api/workflow/applications") ?? []);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<ApplicationRow>()); }
    }
    [HttpGet("/staff/reports.csv"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> ReportCsv()
    {
        try
        {
            var rows = await api.Get<List<ApplicationRow>>("api/workflow/applications") ?? [];
            static string Cell(string? v)
            {
                v ??= "";
                if (v.TrimStart().StartsWith('=') || v.TrimStart().StartsWith('+') || v.TrimStart().StartsWith('-') || v.TrimStart().StartsWith('@'))
                    v = "'" + v;
                return "\"" + v.Replace("\"", "\"\"") + "\"";
            }
            var csv = "Application,Opportunity,Candidate,Status,Updated UTC\r\n" + string.Join("\r\n", rows.Select(x => string.Join(",", new[] { x.Id.ToString(), x.JobTitle, x.CandidateName, x.Status, x.UpdatedAt.ToString("O") }.Select(Cell))));
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", "jobmatch-recruitment.csv");
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return RedirectToAction(nameof(Reports)); }
    }
    [HttpGet("/staff/activity"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Activity()
    {
        Portal("Recent activity");
        try
        {
            return View((await api.Get<StaffModel>("api/workflow/staff"))?.Audit ?? []);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<AuditRow>()); }
    }
    [HttpGet("/staff/alumni"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> AlumniDirectory()
    {
        Portal("Alumni directory");
        try
        {
            ViewData["Accounts"] = await api.Get<List<UserDto>>("api/Users") ?? [];
            return View(await api.Get<List<AlumniDto>>("api/Alumni") ?? []);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<AlumniDto>()); }
    }
}
