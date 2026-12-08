using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Services;
using JobMatchAI.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Web.Controllers;

[Authorize(Roles = "Employer")]
public class EmployerController(CareerApi api) : Controller
{
    private Task<EmployerDto?> OwnCompany() => api.Get<EmployerDto>($"api/Employers/user/{api.UserId}");
    private void Portal(string title)
    {
        ViewData["Title"] = title;
        ViewData["Portal"] = true;
    }
    [HttpGet("/portal/company")]
    public async Task<IActionResult> Company()
    {
        Portal("Company Profile");
        try
        {
            var company = await OwnCompany();
            if (company != null)
                ViewData["EmployerStatus"] = await api.EmployerReviewStatus();
            return View(company ?? new EmployerDto());
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(new EmployerDto()); }
    }
    [HttpPost("/portal/company")]
    public async Task<IActionResult> Company(EmployerDto input)
    {
        Portal("Company Profile");
        if (!string.IsNullOrWhiteSpace(input.Website) && (!Uri.TryCreate(input.Website, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")))
            ModelState.AddModelError("Website", "Use an HTTP or HTTPS website address.");
        if (!ModelState.IsValid)
            return View(input);
        try
        {
            var current = await OwnCompany();
            await api.Save<EmployerDto>(current == null ? HttpMethod.Post : HttpMethod.Put, current == null ? "api/Employers" : $"api/Employers/{current.Id}", input with
            {
                Id = current?.Id ?? Guid.Empty,
                UserId = api.UserId
            });
            TempData["Success"] = "Company profile saved. Staff verification is required after changes.";
            return RedirectToAction(nameof(Company));
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(input); }
    }
    [HttpGet("/portal/manage-jobs")]
    public async Task<IActionResult> Jobs()
    {
        Portal("Vacancies");
        var draft = new JobPostingDto();
        if (HttpContext.Session.GetString("job-draft") is string saved)
            try
            {
                draft = System.Text.Json.JsonSerializer.Deserialize<JobPostingDto>(saved) ?? draft;
            }
            catch (System.Text.Json.JsonException) { }
        ViewData["JobDraft"] = draft;
        var draftSkills = new HashSet<Guid>();
        if (HttpContext.Session.GetString("job-draft-skills") is string savedSkills)
            try
            {
                draftSkills = System.Text.Json.JsonSerializer.Deserialize<HashSet<Guid>>(savedSkills) ?? draftSkills;
            }
            catch (System.Text.Json.JsonException) { }
        var jobs = new List<JobPostingDto>();
        var catalog = new List<SkillDto>();
        try
        {
            var company = await OwnCompany();
            if (company == null)
                TempData["Error"] = "Create your company profile before adding job listings.";
            else
            {
                jobs = await api.Get<List<JobPostingDto>>($"api/JobPostings/employer/{company.Id}") ?? [];
                ViewData["EmployerStatus"] = await api.EmployerReviewStatus();
            }
            catalog = await api.SkillCatalog();
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        ViewData["Criteria"] = new VacancyCriteriaForm(VacancyCriteria.Parse(draft.Requirements), catalog, draftSkills);
        return View(jobs);
    }
    [HttpPost("/portal/manage-jobs")]
    public async Task<IActionResult> AddJob(JobPostingDto input, VacancyFormInput criteria)
    {
        var catalog = new List<SkillDto>();
        try
        {
            catalog = await api.SkillCatalog();
        }
        catch (CareerException) { /* Reported below if the employer chose skills. */ }
        var (job, skills) = criteria.Apply(input, catalog, ModelState);
        HttpContext.Session.SetString("job-draft", System.Text.Json.JsonSerializer.Serialize(job));
        HttpContext.Session.SetString("job-draft-skills", System.Text.Json.JsonSerializer.Serialize(criteria.RequiredSkillIds));
        if (input.Deadline?.Date < DeadlineRules.PhilippineToday)
            ModelState.AddModelError("Deadline", "Choose today or a future date in Philippine time.");
        if (input.MinSalary.HasValue && input.MaxSalary < input.MinSalary)
            ModelState.AddModelError("MaxSalary", "Maximum salary must be at least the minimum salary.");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Jobs));
        }
        try
        {
            var company = await OwnCompany() ?? throw new CareerException("Complete your company profile first.");
            var created = await api.Save<JobPostingDto>(HttpMethod.Post, "api/JobPostings", job with
            {
                Id = Guid.Empty,
                EmployerId = company.Id,
                IsActive = true,
                PostedDate = DateTime.UtcNow,
                Deadline = DeadlineRules.EndOfPhilippineDayUtc(input.Deadline)
            });
            HttpContext.Session.Remove("job-draft");
            HttpContext.Session.Remove("job-draft-skills");
            TempData["Success"] = "Opportunity created. Staff approval is required before publication.";
            if (skills.Count > 0)
            {
                try
                {
                    if (created == null || created.Id == Guid.Empty)
                        throw new CareerException("The career service did not return the new opportunity.");
                    await api.SyncRequiredSkills(created.Id, skills);
                }
                catch (CareerException e)
                {
                    TempData.Remove("Success");
                    TempData["Error"] = $"The opportunity was created, but its required skills were not all saved. {e.Message} Open Edit details to review them.";
                }
            }
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Jobs));
    }
    [HttpPost("/portal/manage-jobs/{id:guid}/{actionName}")]
    public async Task<IActionResult> ChangeStatus(Guid id, string actionName)
    {
        if (actionName is not ("close" or "reopen"))
            return BadRequest();
        try
        {
            var company = await OwnCompany() ?? throw new CareerException("Complete your company profile first.");
            var jobs = await api.Get<List<JobPostingDto>>($"api/JobPostings/employer/{company.Id}") ?? [];
            var job = jobs.FirstOrDefault(j => j.Id == id);
            if (job == null)
                return Forbid();
            if (actionName == "reopen" && job.Deadline <= DateTime.UtcNow)
                throw new CareerException("An expired deadline must be updated in the career service before reopening.");
            await api.Save<object>(HttpMethod.Patch, $"api/JobPostings/{id}/{actionName}", new
            {
            });
            TempData["Success"] = "Listing status updated.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Jobs));
    }
}
