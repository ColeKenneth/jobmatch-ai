using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

[Authorize]
public class WorkflowController(CareerApi api, PrivateResumeStore archive) : Controller
{
    private string DraftKey => "resume-draft:" + api.UserId.ToString("N");
    void Portal(string title)
    {
        ViewData["Title"] = title;
        ViewData["Portal"] = true;
    }
    async Task<bool> Save(string path, object data, string success)
    {
        try
        {
            await api.Save<object>(HttpMethod.Post, path, data);
            TempData["Success"] = success;
            return true;
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return false; }
    }
    [HttpGet("/portal/alumni"), Authorize(Roles = "Alumni")]
    public async Task<IActionResult> Alumni()
    {
        Portal("Alumni Profile");
        try
        {
            var profile = await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}") ?? new AlumniDto();
            var text = (await api.Get<AlumniResumeModel>("api/workflow/alumni/resume"))?.ResumeText ?? HttpContext.Session.GetString(DraftKey);
            if (string.IsNullOrWhiteSpace(text) && archive.HasResume(api.UserId)) text = await api.ReviewSavedResume(archive);
            var suggested = AlumniResumeSuggestions.FillMissing(profile, text, User.Identity?.Name, DeadlineRules.PhilippineToday.Year);
            ViewData["AlumniResumeSuggestion"] = suggested != profile;
            return View(suggested);
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(new AlumniDto()); }
    }
    [HttpPost("/portal/alumni"), Authorize(Roles = "Alumni")]
    public async Task<IActionResult> Alumni(AlumniDto input)
    {
        Portal("Alumni Profile");
        if (input.GraduationYear > DeadlineRules.PhilippineToday.Year)
            ModelState.AddModelError(nameof(input.GraduationYear), "Year graduated cannot be in the future.");
        if (!ModelState.IsValid)
            return View(input);
        try
        {
            var current = await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}");
            var saved = await api.Save<AlumniDto>(current == null ? HttpMethod.Post : HttpMethod.Put, current == null ? "api/Alumni" : $"api/Alumni/{current.Id}", input with
            {
                Id = current?.Id ?? Guid.Empty,
                UserId = api.UserId
            });
            TempData["Success"] = "Your alumni profile was saved.";
            if(current == null && saved != null && archive.HasResume(api.UserId))
            {
                try { await api.ImportSavedResume(archive, null); HttpContext.Session.Remove(DraftKey); TempData["Success"] = "Alumni profile saved and private resume linked."; }
                catch (CareerException e) { TempData["Error"] = "Profile saved, but the resume still needs importing. " + e.Message; }
            }
            return RedirectToAction(nameof(Alumni));
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(input); }
    }
    [HttpGet("/portal/applications")]
    public async Task<IActionResult> Applications()
    {
        Portal(User.IsInRole("Employer") ? "Applicants" : "Applications");
        try
        {
            return View((await api.Get<List<ApplicationRow>>("api/workflow/applications") ?? []).Where(a => !a.CoverNote.StartsWith("DEMO", StringComparison.Ordinal)).ToList());
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<ApplicationRow>()); }
    }
    [HttpPost("/portal/applications/{id:guid}"), Authorize(Roles = "Student,Alumni")]
    public async Task<IActionResult> Apply(Guid id, string coverNote, bool shareResumeText)
    {
        if (string.IsNullOrWhiteSpace(coverNote) || coverNote.Trim().Length is < 10 or > 4000)
        {
            TempData["Error"] = "Write an application note between 10 and 4,000 characters.";
            return LocalRedirect("/jobs/" + id);
        }
        if (!await Save("api/workflow/applications/" + id, new
        {
            coverNote,
            shareResumeText
        }, "Application submitted. You can follow it in Applications and Inbox."))
        {
            TempData["ApplicationDraft"] = coverNote;
            return LocalRedirect("/jobs/" + id);
        }
        return RedirectToAction(nameof(Applications));
    }
    [HttpPost("/portal/applications/{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, string status, string? note)
    {
        await Save($"api/workflow/applications/{id}/status", new
        {
            status,
            note
        }, "Application status updated. The conversation includes the update.");
        return RedirectToAction(nameof(Applications));
    }
    [HttpGet("/portal/inbox")]
    public async Task<IActionResult> Inbox(string? kind, string? status)
    {
        Portal("Inbox");
        try
        {
            var rows = await api.Get<List<ConversationRow>>("api/workflow/inbox") ?? [];
            ViewData["Kind"] = kind;
            ViewData["Status"] = status;
            if (kind is "Support" or "Recruitment")
                rows = rows.Where(x => x.Kind == kind).ToList();
            if (status is "Open" or "Resolved")
                rows = rows.Where(x => x.Status == status).ToList();
            return View(rows);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<ConversationRow>()); }
    }
    [HttpGet("/portal/inbox/{id:guid}")]
    public async Task<IActionResult> Thread(Guid id)
    {
        Portal("Conversation");
        try
        {
            var t = await api.Get<ThreadModel>($"api/workflow/inbox/{id}");
            return t == null ? NotFound() : View(t);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return RedirectToAction(nameof(Inbox)); }
    }
    [HttpPost("/portal/inbox/{id:guid}")]
    public async Task<IActionResult> Reply(Guid id, string message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 4000)
            TempData["Error"] = "Enter a message up to 4,000 characters.";
        else if (!await Save($"api/workflow/inbox/{id}", new
        {
            message
        }, "Message sent."))
            TempData["MessageDraft"] = message;
        return RedirectToAction(nameof(Thread), new
        {
            id
        });
    }
    [HttpGet("/portal/contact-placement")]
    public IActionResult Support(Guid? jobId, string? topic = null)
    {
        Portal("Contact Placement");
        return View(jobId.HasValue ? new SupportForm { Subject = "Suspicious vacancy", Message = $"Vacancy reference: {jobId.Value}\n\nWhat happened: " } : topic == "skills" ? new SupportForm { Subject = "Request starter skills", Message = "Please add starter skills relevant to my WCC program. My program is: " } : new SupportForm());
    }
    [HttpPost("/portal/contact-placement")]
    public async Task<IActionResult> Support(SupportForm input)
    {
        Portal("Contact Placement");
        if (!input.ShareAiExcerpt && !string.IsNullOrWhiteSpace(input.AiExcerpt))
            ModelState.AddModelError("ShareAiExcerpt", "Confirm sharing before including selected AI context.");
        if (!ModelState.IsValid)
            return View(input);
        try
        {
            var result = await api.Save<Dictionary<string, Guid>>(HttpMethod.Post, "api/workflow/support", input);
            TempData["Success"] = "Your request was sent to the Placement Office.";
            return RedirectToAction(nameof(Thread), new
            {
                id = result!["id"]
            });
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(input); }
    }
    [HttpPost("/portal/inbox/{id:guid}/resolve"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Resolve(Guid id, bool resolved)
    {
        await Save($"api/workflow/inbox/{id}/resolve", new
        {
            resolved
        }, resolved ? "Support request resolved." : "Support request reopened.");
        return RedirectToAction(nameof(Thread), new
        {
            id
        });
    }
    [HttpGet("/staff"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Staff()
    {
        Portal("Staff Workspace");
        try
        {
            return View(await api.Get<StaffModel>("api/workflow/staff") ?? new StaffModel());
        }
        catch (CareerException e) { return View(new StaffModel { Error = e.Message }); }
    }
    [HttpPost("/staff/employers/{id:guid}/verify"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Verify(Guid id, bool resolved, bool reviewed)
    {
        await Save($"api/workflow/staff/employers/{id}/verify", new
        {
            resolved, reviewed
        }, "Employer verification updated.");
        return RedirectToAction(nameof(Staff));
    }
    [HttpPost("/staff/jobs/{id:guid}/approve"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Approve(Guid id, bool resolved, bool reviewed)
    {
        await Save($"api/workflow/staff/jobs/{id}/approve", new
        {
            resolved, reviewed
        }, "Publication decision saved.");
        return RedirectToAction(nameof(Staff));
    }
    [HttpGet("/staff/users"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Users()
    {
        Portal("Account Management");
        try
        {
            return View(await api.Get<List<UserDto>>("api/Users") ?? []);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<UserDto>()); }
    }
    [HttpPost("/staff/users/{id:guid}/state"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> UserState(Guid id, bool active)
    {
        await Save($"api/workflow/staff/users/{id}/state", new
        {
            resolved = active
        }, "Account status updated.");
        return RedirectToAction(nameof(Users));
    }
    [HttpGet("/portal/alumni-resume"), Authorize(Roles = "Alumni")]
    public async Task<IActionResult> AlumniResume()
    {
        Portal("Resume");
        try
        {
            var profile = await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}");
            var model = await api.Get<AlumniResumeModel>("api/workflow/alumni/resume") ?? new AlumniResumeModel(null, null);
            ViewData["ResumeDraft"] = profile == null;
            if (string.IsNullOrWhiteSpace(model.ResumeText) && archive.HasResume(api.UserId))
            {
                var text = HttpContext.Session.GetString(DraftKey) ?? await api.ReviewSavedResume(archive);
                HttpContext.Session.SetString(DraftKey, text);
                ViewData["ResumeUnlinked"] = true;
                model = model with { ResumeText = text };
            }
            return View(model);
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View(new AlumniResumeModel(null, null)); }
    }
    [HttpPost("/portal/alumni-resume"), Authorize(Roles = "Alumni"), RequestSizeLimit(31 * 1024 * 1024)]
    public async Task<IActionResult> AlumniResume(IFormFile? file, bool useAi = false)
    {
        if (file == null || file.Length == 0 || file.Length > 30L * 1024 * 1024 || !new[] { ".pdf", ".docx" }.Contains(Path.GetExtension(file.FileName).ToLowerInvariant()))
        {
            TempData["Error"] = "Choose a text-based PDF or DOCX, up to 30 MB.";
            return RedirectToAction(nameof(AlumniResume));
        }
        try
        {
            var profile = await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}");
            if(profile == null)
            {
                var text = await api.ReviewResume(file);
                await archive.Save(api.UserId, file, HttpContext.RequestAborted);
                HttpContext.Session.SetString(DraftKey, text);
                TempData["Success"] = "Resume scanned privately. Complete your alumni eligibility details to link it to your profile.";
                return RedirectToAction(nameof(AlumniResume));
            }
            await api.UploadAlumni(file, useAi);
            await archive.Save(api.UserId, file, HttpContext.RequestAborted);
            HttpContext.Session.Remove(DraftKey);
            TempData["Success"] = "Resume text processed and original saved privately. You choose whether to share extracted text when applying.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { TempData["Error"] = "Text was processed, but the original could not be saved. Check disk space and try again."; }
        return RedirectToAction(nameof(AlumniResume));
    }

    [Authorize(Roles = "Alumni"), HttpPost("/portal/alumni-resume/import-saved")]
    public async Task<IActionResult> ImportSavedAlumniResume()
    {
        try
        {
            if(await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}") == null) throw new CareerException("Complete alumni eligibility details first.");
            await api.ImportSavedResume(archive, null); HttpContext.Session.Remove(DraftKey);
            TempData["Success"] = "Saved resume imported into your alumni profile.";
        }
        catch(CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(AlumniResume));
    }

}
