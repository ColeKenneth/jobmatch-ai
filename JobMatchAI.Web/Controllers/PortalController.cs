using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

[Authorize]
public class PortalController(CareerApi api, PrivateResumeStore archive) : Controller
{
    private void Portal(string title)
    {
        ViewData["Title"] = title;
        ViewData["Portal"] = true;
    }
    private string DraftKey => "resume-draft:" + api.UserId.ToString("N");
    private async Task<WorkspaceModel> Workspace()
    {
        var m = new WorkspaceModel();
        if (!User.IsInRole("Student"))
            return m;
        try
        {
            m.Student = await api.OwnStudent();
            m.DraftResumeText = HttpContext.Session.GetString(DraftKey);
            if (m.Student != null)
            {
                m.StudentSkills = await api.Get<List<StudentSkillDto>>($"api/StudentSkills/student/{m.Student.Id}") ?? [];
                m.Certifications = await api.Get<List<CertificationDto>>($"api/Certifications/student/{m.Student.Id}") ?? [];
            }
        }
        catch (CareerException e) { m.Error = e.Message; }
        return m;
    }
    [HttpGet("/dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        Portal("My workspace");
        if (User.IsInRole("Admin") || User.IsInRole("PlacementOfficer"))
            return LocalRedirect("/staff");
        var model = await Workspace();
        try
        {
            model.Applications = (await api.Get<List<ApplicationRow>>("api/workflow/applications") ?? []).Where(a => !a.CoverNote.StartsWith("DEMO", StringComparison.Ordinal)).ToList();
            model.Conversations = await api.Get<List<ConversationRow>>("api/workflow/inbox") ?? [];
            if (User.IsInRole("Employer"))
            {
                model.Company = await api.Get<EmployerDto>($"api/Employers/user/{api.UserId}");
                if (model.Company != null)
                {
                    model.Jobs = await api.Get<List<JobPostingDto>>($"api/JobPostings/employer/{model.Company.Id}") ?? [];
                    model.EmployerStatus = await api.EmployerReviewStatus();
                }
            }
            if (User.IsInRole("Alumni"))
            {
                model.Alumni = await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}");
                if (model.Alumni != null)
                {
                    model.HasAlumniResume = !string.IsNullOrWhiteSpace((await api.Get<AlumniResumeModel>("api/workflow/alumni/resume"))?.ResumeText);
                    model.EmploymentRecords = (await api.Get<List<EmploymentHistoryDto>>($"api/EmploymentHistories/alumni/{model.Alumni.Id}") ?? []).Count;
                }
            }
        }
        catch (CareerException e) { model.Error = e.Message; }
        if ((model.Student != null || model.Alumni != null) && model.Error == null)
            try
            {
                model.Ranked = (await api.RankedMatches() ?? []).Where(r => r.Match.HasCriteria).Take(3).ToList();
            }
            catch (CareerException) { /* The dashboard still works without top matches. */ }
        model.Steps = NextSteps(model);
        return View(model);
    }

    /// <summary>A short, ordered checklist per role, like a profile-strength meter on job sites.</summary>
    private List<NextStep> NextSteps(WorkspaceModel m)
    {
        var applied = m.Applications.Count > 0;
        if (User.IsInRole("Student"))
        {
            List<NextStep> steps =
            [
                new("Choose your career program", "Your program helps match relevant vacancies; it is not official school verification.", !string.IsNullOrWhiteSpace(m.Student?.Program), "/portal/profile/edit", "Add details"),
                new("Upload your resume", "Skills in your resume are added to your profile for review.", !string.IsNullOrWhiteSpace(m.Student?.ResumeText), "/portal/resume", "Upload"),
                new("Record at least 3 skills", $"{m.StudentSkills.Count} recorded so far.", m.StudentSkills.Count >= 3, "/portal/skills", "Add skills")
            ];
            var resumeText = string.IsNullOrWhiteSpace(m.Student?.ResumeText) ? m.DraftResumeText : m.Student?.ResumeText;
            var pending = ResumeReview.CertificationCandidates(resumeText)
                .Any(line => !m.Certifications.Any(c => string.Equals(c.Name.Trim(), line.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (pending || m.Certifications.Count > 0)
                steps.Add(new("Review certifications", "Review credentials detected in your resume or already saved on your profile.", !pending && m.Certifications.Count > 0, "/portal/skills#certifications", "Review"));
            steps.Add(new("Apply to a vacancy", "Compare your match first, then introduce yourself to the employer.", applied, "/portal/recommendations", "See matches"));
            return steps;
        }
        if (User.IsInRole("Alumni"))
            return
            [
                new("Complete your alumni profile", "Program and graduation year are used for matching.", m.Alumni != null, "/portal/alumni", "Add details"),
                new("Upload your resume", "Skills and certificates in your resume count toward matches.", m.HasAlumniResume, "/portal/alumni-resume", "Upload"),
                new("Add your employment history", "Dated work records count as experience.", m.EmploymentRecords > 0, "/portal/employment", "Add"),
                new("Apply to a vacancy", "Compare your match first, then introduce yourself to the employer.", applied, "/portal/recommendations", "See matches")
            ];
        if (User.IsInRole("Employer"))
        {
            var verified = m.EmployerStatus?.Verified == true;
            return
            [
                new("Create your company profile", "Candidates and the Placement Office review it.", m.Company != null, "/portal/company", "Set up"),
                new("Get verified by the Placement Office", verified ? "Your company is verified." : "The Placement Office confirms your company through an official contact.", verified),
                new("Post a vacancy with matching criteria", "Required skills, programs and certifications let candidates see how they match.", m.Jobs.Count > 0, "/portal/manage-jobs#create", "Post"),
                new("Get a vacancy published", "The Placement Office approves each vacancy before candidates can see it.", m.EmployerStatus?.ApprovedJobIds.Count > 0)
            ];
        }
        return [];
    }
    /// <summary>LinkedIn-style profile for students and alumni; each section links to its edit form.</summary>
    [HttpGet("/portal/profile")]
    public async Task<IActionResult> Profile()
    {
        Portal("Profile");
        if (User.IsInRole("Employer"))
            return LocalRedirect("/portal/company");
        if (!User.IsInRole("Student") && !User.IsInRole("Alumni"))
            return View("Account");
        CandidateProfileView? profile = null;
        ViewData["OwnResumeText"] = HttpContext.Session.GetString(DraftKey);
        try
        {
            profile = await api.Get<CandidateProfileView>($"api/workflow/candidates/{api.UserId}/profile");
            ViewData["OwnResumeText"] = (User.IsInRole("Student") ? (await api.OwnStudent())?.ResumeText : (await api.Get<AlumniResumeModel>("api/workflow/alumni/resume"))?.ResumeText) ?? HttpContext.Session.GetString(DraftKey);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return View("ProfileView", new CandidateProfilePage(profile, true));
    }

    [Authorize(Roles = "Student"), HttpGet("/portal/profile/edit")]
    public async Task<IActionResult> EditProfile()
    {
        Portal("Edit profile");
        try
        {
            var student = await api.OwnStudent();
            ViewData["AcademicStatus"] = student == null ? null : await api.OwnAcademicStatus();
            return View("Profile", student ?? new StudentDto());
        }
        catch (CareerException e) { ModelState.AddModelError("", e.Message); return View("Profile", new StudentDto()); }
    }

    [Authorize(Roles = "Student"), HttpGet("/portal/profile/academic")]
    public IActionResult AcademicVerification() => RedirectToAction(nameof(EditProfile));

    [Authorize(Roles = "Student"), HttpPost("/portal/profile/career")]
    public async Task<IActionResult> SaveCareerProgram(string? program)
    {
        try
        {
            await api.Save<object>(HttpMethod.Post, "api/Students/career-profile", new { Program = program });
            TempData["Success"] = "Career program saved. School verification is separate.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(EditProfile));
    }

    /// <summary>An applicant's profile, for the employer whose vacancy they applied to.</summary>
    [Authorize(Roles = "Employer"), HttpGet("/portal/candidates/{userId:guid}")]
    public async Task<IActionResult> Candidate(Guid userId)
    {
        Portal("Applicant profile");
        try
        {
            var profile = await api.Get<CandidateProfileView>($"api/workflow/candidates/{userId}/profile");
            return profile == null ? NotFound() : View("ProfileView", new CandidateProfilePage(profile, false));
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return LocalRedirect("/portal/applications"); }
    }
    // Legacy academic form submissions no longer collect or update registrar details.
    [Authorize(Roles = "Student"), HttpPost("/portal/profile")]
    public IActionResult LegacyProfileSave() => RedirectToAction(nameof(EditProfile));

    [Authorize(Roles = "Student"), HttpGet("/portal/resume")]
    public async Task<IActionResult> Resume()
    {
        Portal("Resume");
        var model = await Workspace();
        if (string.IsNullOrWhiteSpace(model.Student?.ResumeText) && string.IsNullOrWhiteSpace(model.DraftResumeText) && archive.HasResume(api.UserId))
            try { model.DraftResumeText = await api.ReviewSavedResume(archive); HttpContext.Session.SetString(DraftKey, model.DraftResumeText); }
            catch (CareerException e) { model.Error = e.Message; }
        return View(model);
    }
    [Authorize(Roles = "Student"), HttpPost("/portal/resume"), RequestSizeLimit(31 * 1024 * 1024)]
    public async Task<IActionResult> Resume(IFormFile? file, bool useAi = false, bool shareNewSkills = false)
    {
        Portal("Resume");
        if (file == null || file.Length == 0 || file.Length > 30L * 1024 * 1024 || !new[] { ".pdf", ".docx" }.Contains(Path.GetExtension(file.FileName).ToLowerInvariant()))
            ModelState.AddModelError("", "Choose a text-based PDF or DOCX, up to 30 MB.");
        if (ModelState.IsValid)
            try
            {
                var student = await api.OwnStudent();
                if (student == null)
                {
                    // Validate the document before creating a career-only record.
                    await api.ReviewResume(file!);
                    await api.Save<object>(HttpMethod.Post, "api/Students/career-profile", new { Program = "" });
                    student = await api.OwnStudent() ?? throw new CareerException("Career profile could not be created. Please retry.");
                }
                await api.Upload(student.Id, file!, useAi, shareNewSkills);
                await archive.Save(api.UserId, file!, HttpContext.RequestAborted);
                HttpContext.Session.Remove(DraftKey);
                TempData["Success"] = "Resume saved. Review detected background and skills; existing profile values are preserved. Optional AI analysis falls back to local scanning if unavailable.";
                return RedirectToAction(nameof(Resume));
            }
            catch (CareerException e) { ModelState.AddModelError("", e.Message); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ModelState.AddModelError("", "Text was processed, but the private original could not be saved. Check disk space before uploading again."); }
        return View(await Workspace());
    }
    [Authorize(Roles = "Student"), HttpPost("/portal/resume/import-saved")]
    public async Task<IActionResult> ImportSavedResume()
    {
        try
        {
            var student = await api.OwnStudent() ?? throw new CareerException("Create your career profile before linking your private resume.");
            await api.ImportSavedResume(archive, student.Id);
            HttpContext.Session.Remove(DraftKey);
            TempData["Success"] = "Saved resume imported and recognized skills linked to your profile.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Resume));
    }
    [Authorize(Roles = "Student"), HttpGet("/portal/skills")]
    public async Task<IActionResult> Skills()
    {
        Portal("Skills & Certifications");
        var m = await Workspace();
        try
        {
            m.Skills = await api.Get<List<SkillDto>>("api/Skills") ?? [];
        }
        catch (CareerException e) { m.Error = e.Message; }
        return View(m);
    }
    [Authorize(Roles = "Student"), HttpPost("/portal/skills")]
    public async Task<IActionResult> AddSkill(Guid skillId, int proficiencyLevel, int? yearsOfExperience)
    {
        if (skillId == Guid.Empty || proficiencyLevel is < 1 or > 5 || yearsOfExperience is < 0 or > 50)
        {
            TempData["Error"] = "Choose a skill, proficiency from 1 to 5, and experience from 0 to 50 years.";
            return RedirectToAction(nameof(Skills));
        }
        try
        {
            var student = await api.OwnStudent() ?? throw new CareerException("Choose your career program or upload your resume first.");
            await api.Save<StudentSkillDto>(HttpMethod.Post, $"api/StudentSkills/student/{student.Id}", new StudentSkillDto { StudentId = student.Id, SkillId = skillId, ProficiencyLevel = proficiencyLevel, YearsOfExperience = yearsOfExperience });
            TempData["Success"] = "Skill added.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Skills));
    }
    [Authorize(Roles = "Student"), HttpPost("/portal/certifications")]
    public async Task<IActionResult> AddCertification(CertificationDto input)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Check the certification name, issuer, dates and verification URL.";
            return RedirectToAction(nameof(Skills), new { addCertification = true });
        }
        try
        {
            var student = await api.OwnStudent() ?? throw new CareerException("Choose your career program or upload your resume first.");
            await api.Save<CertificationDto>(HttpMethod.Post, $"api/Certifications/student/{student.Id}", input with
            {
                Id = Guid.Empty,
                StudentId = student.Id
            });
            TempData["Success"] = "Certification added.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return RedirectToAction(nameof(Skills), new { addCertification = true }); }
        return RedirectToAction(nameof(Skills));
    }
    [Authorize(Roles = "Student,Alumni"), HttpGet("/portal/recommendations")]
    public async Task<IActionResult> Recommendations(Guid? jobId, string? type = null, bool? courseOnly = null)
    {
        Portal("Job matches");
        var m = User.IsInRole("Alumni") ? new WorkspaceModel() : await Workspace();
        try
        {
            if (User.IsInRole("Alumni"))
                m.Alumni = await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}");
            if (m.Student != null || m.Alumni != null)
            {
                m.MatchType = Enum.TryParse<JobMatchAI.Domain.Enums.EmploymentType>(type, true, out var parsed) && Enum.IsDefined(parsed) ? parsed.ToString() : null;
                m.CourseOnly = courseOnly ?? !string.IsNullOrWhiteSpace(m.Student?.Program ?? m.Alumni?.Program);
                // Every published vacancy is scored by the API with the same formula as a single comparison.
                m.Ranked = (await api.RankedMatches() ?? []).Where(r => !string.IsNullOrWhiteSpace(r.Title)).ToList();
                m.Ranked = m.Ranked.Where(r => (m.MatchType == null || r.EmploymentType.ToString() == m.MatchType) && (!m.CourseOnly || r.Match.FeatureContributions.Any(c => c.FeatureName == "Program" && c.IsSpecified && c.Value > 0))).ToList();
                var selected = jobId is { } id ? m.Ranked.FirstOrDefault(r => r.JobId == id) : m.Ranked.FirstOrDefault(r => r.Match.HasCriteria);
                if (jobId != null && selected == null)
                    m.Error = "That vacancy is not available in these results. Choose another or clear the filters.";
                m.SelectedJobId = selected?.JobId;
                m.Comparison = selected?.Match;
            }
        }
        catch (CareerException e) { m.Error = e.Message; }
        return View(m);
    }
    [Authorize(Roles = "Student,Employer,Admin,PlacementOfficer"), HttpGet("/portal/placements")]
    public async Task<IActionResult> Placements()
    {
        Portal("Placements");
        if (!User.IsInRole("Student"))
        {
            try
            {
                return View("HiredPlacements", (await api.Get<List<ApplicationRow>>("api/workflow/applications") ?? []).Where(x => x.Status == "Hired").ToList());
            }
            catch (CareerException e) { TempData["Error"] = e.Message; return View("HiredPlacements", new List<ApplicationRow>()); }
        }
        var m = await Workspace();
        try
        {
            if (m.Student != null)
                m.Placements = await api.Get<List<PlacementRecordDto>>($"api/Placements/student/{m.Student.Id}") ?? [];
        }
        catch (CareerException e) { m.Error = e.Message; }
        return View(m);
    }
}
