using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

public sealed record CompanyVerificationView(bool Verified);

public class HomeController(CareerApi api, ExternalJobs feeds) : Controller
{
    private static bool Visible(JobPostingDto j) => !ExternalJobs.Fictional(j.Description) && j.IsActive && (j.Deadline == null || j.Deadline.Value > DateTime.UtcNow);
    private async Task<List<JobBoardItem>> Board() => (await api.Get<List<JobBoardItem>>("api/jobboard") ?? []).Where(item => Visible(item.Job)).ToList();

    /// <summary>A signed-in student's linked skill IDs, or null for everyone else (no badges are shown).</summary>
    private async Task<IReadOnlySet<Guid>?> MySkills()
    {
        if (!User.IsInRole("Student"))
            return null;
        try
        {
            var student = await api.OwnStudent();
            if (student == null)
                return null;
            return (await api.Get<List<StudentSkillDto>>($"api/StudentSkills/student/{student.Id}") ?? []).Select(s => s.SkillId).ToHashSet();
        }
        catch (CareerException) { return null; }
    }

    /// <summary>A signed-in student's or alumnus's weighted score per vacancy, or null for everyone else.</summary>
    private async Task<IReadOnlyDictionary<Guid, double>?> MatchScores()
    {
        if (!User.IsInRole("Student") && !User.IsInRole("Alumni"))
            return null;
        try
        {
            var ranked = await api.RankedMatches();
            return ranked?.Where(r => r.Match.HasCriteria).ToDictionary(r => r.JobId, r => r.Match.MatchScore);
        }
        catch (CareerException) { return null; }
    }

    /// <summary>Remote listings open to applicants in the Philippines (or anywhere in Asia, or worldwide).</summary>
    public static bool OpenToPhilippines(ExternalJob job) =>
        string.IsNullOrWhiteSpace(job.Location) || System.Text.RegularExpressions.Regex.IsMatch(job.Location,
            @"\b(worldwide|anywhere|global|asia|apac|philippines|southeast asia|sea)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    [HttpGet("/")]
    public async Task<IActionResult> Index()
    {
        ViewData["Title"] = "Home"; var m = new CatalogModel();
        try { m.Board = (await Board()).Take(3).ToList(); m.MySkills = await MySkills(); m.MatchScores = await MatchScores(); } catch (CareerException e) { m.Error = e.Message; }
        m.External = await feeds.Get(HttpContext.RequestAborted);
        if (m.External != null) m.External = m.External with { Jobs = m.External.Jobs.Where(OpenToPhilippines).ToList() };
        return View(m);
    }

    private async Task<string?> RegisteredProgram()
    {
        if (User.IsInRole("Student")) return JobMatchAI.Domain.AcademicPrograms.KnownCode((await api.OwnStudent())?.Program);
        if (User.IsInRole("Alumni")) return JobMatchAI.Domain.AcademicPrograms.KnownCode((await api.Get<AlumniDto>($"api/Alumni/user/{api.UserId}"))?.Program);
        return null;
    }

    [HttpGet("/jobs")]
    public async Task<IActionResult> Jobs(string? q, string? where, string? type, string? sort, Guid? id, string? remote, string? program = null)
    {
        ViewData["Title"] = "Jobs";
        var m = new CatalogModel { Query = q?.Trim() ?? "", Where = where?.Trim() ?? "", Filter = type, Sort = sort is "closing" or "match" ? sort : "newest", ShowAllRemote = remote == "all" };
        m.ProgramFilter = JobMatchAI.Domain.AcademicPrograms.KnownCode(program);
        bool Matches(string text, string term) => string.IsNullOrWhiteSpace(term) || text.Contains(term, StringComparison.OrdinalIgnoreCase);
        try
        {
            if (program == null) m.ProgramFilter = await RegisteredProgram();
            m.MySkills = await MySkills();
            m.MatchScores = await MatchScores();
            if (m.Sort == "match" && m.MySkills == null && m.MatchScores == null) m.Sort = "newest";
            var jobs = (await Board())
                .Where(i => Matches($"{i.Job.Title} {i.CompanyName} {i.Industry} {i.Job.Description} {string.Join(' ', i.RequiredSkills.Select(s => s.Name))}", m.Query))
                .Where(i => Matches(i.Job.Location, m.Where))
                .Where(i => m.ProgramFilter == null || VacancyCriteria.Parse(i.Job.Requirements).HasProgram(m.ProgramFilter))
                .Where(i => string.IsNullOrEmpty(type) || i.Job.EmploymentType.ToString().Equals(type, StringComparison.OrdinalIgnoreCase));
            m.Board = m.Sort switch
            {
                "closing" => jobs.OrderBy(i => i.Job.Deadline ?? DateTime.MaxValue).ThenByDescending(i => i.Job.PostedDate).ToList(),
                // Best match uses the full weighted score; without one, the share of required skills.
                "match" when m.MatchScores != null => jobs.OrderByDescending(i => m.ScoreFor(i.Job.Id) ?? -1).ThenByDescending(i => i.Job.PostedDate).ToList(),
                "match" => jobs.OrderByDescending(i => i.RequiredSkills.Count == 0 ? -1 : (double)i.RequiredSkills.Count(s => m.MySkills!.Contains(s.Id)) / i.RequiredSkills.Count)
                    .ThenByDescending(i => i.Job.PostedDate).ToList(),
                _ => jobs.OrderByDescending(i => i.Job.PostedDate).ToList()
            };
            m.Selected = m.Board.FirstOrDefault(i => i.Job.Id == id) ?? m.Board.FirstOrDefault();
        }
        catch (CareerException e) { m.Error = e.Message; }
        m.External = await feeds.Get(HttpContext.RequestAborted);
        if (m.External != null)
        {
            var external = m.External.Jobs
                .Where(j => m.ProgramFilter == null)
                .Where(j => Matches($"{j.Title} {j.Company}", m.Query) && (m.Where.Equals("Remote", StringComparison.OrdinalIgnoreCase) || Matches(j.Location, m.Where)))
                .Where(j => string.IsNullOrWhiteSpace(type) || j.Type.Equals(type, StringComparison.OrdinalIgnoreCase)).ToList();
            var eligible = external.Where(OpenToPhilippines).ToList();
            m.HiddenRemote = external.Count - eligible.Count;
            m.External = m.External with { Jobs = m.ShowAllRemote ? external : eligible };
        }
        return View(m);
    }

    [HttpGet("/jobs/{id:guid}")]
    public async Task<IActionResult> Job(Guid id)
    {
        ViewData["Title"] = "Opportunity";
        try
        {
            var mySkills = await MySkills();
            var published = (await Board()).FirstOrDefault(i => i.Job.Id == id);
            if (published != null)
            {
                ViewData["Title"] = published.Job.Title;
                var scores = await MatchScores();
                double? score = scores != null && scores.TryGetValue(id, out var s) ? s : null;
                return View(new JobDetailView(published.Job, published.CompanyName, published.Industry, published.RequiredSkills, mySkills, false, score, true));
            }
            // Not published (for example an employer previewing its own vacancy under review).
            var job = await api.Get<JobPostingDto>($"api/JobPostings/{id}");
            if (job == null) return NotFound();
            var required = (await api.JobSkills(id)).Where(link => link.IsRequired).Select(link => link.SkillId).ToHashSet();
            var skills = required.Count == 0 ? [] : (await api.SkillCatalog()).Where(skill => required.Contains(skill.Id)).Select(skill => new SkillRef(skill.Id, skill.Name)).OrderBy(s => s.Name).ToList();
            ViewData["Title"] = job.Title;
            return View(new JobDetailView(job, null, null, skills, mySkills, false));
        }
        catch (CareerException e) { ViewData["Message"] = e.Message; return View("Error"); }
    }
    [HttpGet("/skills")]
    public async Task<IActionResult> Skills(string? q, string? category)
    {
        ViewData["Title"] = "Skills"; var m = new CatalogModel { Query = q ?? "", Filter = category };
        try { m.Skills = (await api.Get<List<SkillDto>>("api/Skills") ?? []).Where(s => string.IsNullOrWhiteSpace(q) || $"{s.Name} {s.Description}".Contains(q, StringComparison.OrdinalIgnoreCase)).Where(s => string.IsNullOrWhiteSpace(category) || s.Category.ToString().Equals(category, StringComparison.OrdinalIgnoreCase)).ToList(); } catch (CareerException e) { m.Error = e.Message; }
        return View(m);
    }
    [Authorize, HttpGet("/employers")]
    public async Task<IActionResult> Employers()
    {
        ViewData["Title"] = "Employers"; var m = new CatalogModel();
        try
        {
            var jobs = (await Board()).Select(i => i.Job).ToList();
            foreach (var id in jobs.Where(Visible).Select(j => j.EmployerId).Distinct().Take(60)) { var employer = await api.Get<EmployerDto>($"api/Employers/{id}"); if (employer != null) m.Employers.Add(employer); }
        }
        catch (CareerException e) { m.Error = e.Message; }
        m.External = await feeds.Get(HttpContext.RequestAborted);
        return View(m);
    }
    [Authorize, HttpGet("/employers/{id:guid}")]
    public async Task<IActionResult> Employer(Guid id)
    {
        ViewData["Title"] = "Employer";
        try
        {
            var employer = await api.Get<EmployerDto>($"api/Employers/{id}");
            if (employer == null) return NotFound();
            ViewData["Title"] = employer.CompanyName;
            ViewData["Jobs"] = (await Board()).Where(item => item.Job.EmployerId == id).ToList();
            ViewData["MySkills"] = await MySkills();
            var company = (await api.Get<List<FeedCompanyView>>("api/feed/companies") ?? []).FirstOrDefault(c => c.EmployerId == id);
            ViewData["Company"] = company;
            ViewData["CompanyVerified"] = company != null || ((List<JobBoardItem>)ViewData["Jobs"]!).Count > 0;
            // Staff and owners can see unpublished profiles; check current review separately.
            if (!(bool)ViewData["CompanyVerified"]!)
            {
                try { ViewData["CompanyVerified"] = (await api.Get<CompanyVerificationView>($"api/workflow/company-verification/{id}"))?.Verified == true; }
                catch (CareerException) { /* Fail closed: no verified badge. */ }
            }
            return View(employer);
        }
        catch (CareerException e) { ViewData["Message"] = e.Message; return View("Error"); }
    }
    [HttpGet("/getting-started")] public IActionResult GettingStarted() { ViewData["Title"] = "Getting Started"; return View(); }
    [HttpGet("/about")] public IActionResult About() { ViewData["Title"] = "About Us"; return View(); }
    [HttpGet("/assistant")] public IActionResult Introduction() => Redirect(User.Identity?.IsAuthenticated == true ? "/portal/assistant" : "/login");
    [HttpGet("/error")] public IActionResult Error() { Response.StatusCode = 500; ViewData["Message"] = "We could not complete that request. Please try again."; return View(); }
}
