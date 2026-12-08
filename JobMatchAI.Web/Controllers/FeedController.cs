using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

/// <summary>LinkedIn-style feed: hiring updates from verified employers and announcements from the Placement Office.</summary>
[Authorize]
public class FeedController(CareerApi api) : Controller
{
    private bool Staff => User.IsInRole("Admin") || User.IsInRole("PlacementOfficer");

    private IActionResult Back(string? returnUrl, Guid? postId = null)
    {
        var target = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/feed";
        return LocalRedirect(postId is { } id && !target.Contains('#') ? $"{target}#post-{id}" : target);
    }

    private async Task<bool> Run(Func<Task> action, string? success = null)
    {
        try
        {
            await action();
            if (success != null) TempData["Success"] = success;
            return true;
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return false; }
    }

    [HttpGet("/feed")]
    public async Task<IActionResult> Index(string? filter, Guid? company, DateTime? before)
    {
        ViewData["Title"] = "Feed";
        ViewData["Portal"] = true;
        var m = new FeedPageModel { Filter = filter == "following" ? "following" : "all", EmployerFilter = company };
        try
        {
            var query = new List<string>();
            if (m.Filter == "following") query.Add("following=true");
            if (company is { } employerId) query.Add("employerId=" + employerId);
            if (before is { } cursor) query.Add("before=" + Uri.EscapeDataString(cursor.ToUniversalTime().ToString("O")));
            m.Posts = await api.Get<List<FeedPostView>>("api/feed" + (query.Count == 0 ? "" : "?" + string.Join("&", query))) ?? [];
            m.NextBefore = m.Posts.Count == 20 ? m.Posts[^1].CreatedAt : null;
            m.Companies = await api.Get<List<FeedCompanyView>>("api/feed/companies") ?? [];
            m.EmployerFilterName = m.Companies.FirstOrDefault(c => c.EmployerId == company)?.CompanyName;
            var board = await api.Get<List<JobBoardItem>>("api/jobboard") ?? [];
            if (User.IsInRole("Employer"))
            {
                var status = await api.EmployerReviewStatus();
                var own = await api.Get<EmployerDto>($"api/Employers/user/{api.UserId}");
                m.CanPost = status?.Verified == true;
                m.PostBlockedReason = own == null ? "Create your company profile to post updates." : m.CanPost ? null : "You can post once the Placement Office verifies your company.";
                m.MyJobs = own == null ? [] : board.Where(item => item.Job.EmployerId == own.Id).ToList();
            }
            else
                m.CanPost = Staff;
            if (User.IsInRole("Student"))
            {
                var student = await api.OwnStudent();
                if (student != null)
                    m.MySkills = (await api.Get<List<StudentSkillDto>>($"api/StudentSkills/student/{student.Id}") ?? []).Select(s => s.SkillId).ToHashSet();
            }
            if (User.IsInRole("Student") || User.IsInRole("Alumni"))
                m.MatchScores = (await api.RankedMatches())?.Where(r => r.Match.HasCriteria).ToDictionary(r => r.JobId, r => r.Match.MatchScore);
            m.Jobs = (m.MatchScores is { Count: > 0 } scores
                    ? board.OrderByDescending(i => scores.GetValueOrDefault(i.Job.Id, -1)).ThenByDescending(i => i.Job.PostedDate)
                    : board.OrderByDescending(i => i.Job.PostedDate)).Take(3).ToList();
        }
        catch (CareerException e) { m.Error = e.Message; }
        return View(m);
    }

    [HttpPost("/feed")]
    public async Task<IActionResult> Publish(string? body, Guid? jobId)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 3000)
        {
            TempData["Error"] = "Write a post of up to 3,000 characters.";
            TempData["PostDraft"] = body?.Length > 3000 ? body[..3000] : body;
            return LocalRedirect("/feed");
        }
        if (!await Run(() => api.Save<object>(HttpMethod.Post, "api/feed", new { body = body.Trim(), jobId }), "Your post is live."))
            TempData["PostDraft"] = body;
        return LocalRedirect("/feed");
    }

    [HttpPost("/feed/{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, string? returnUrl)
    {
        await Run(() => api.Delete($"api/feed/{id}"), "Post deleted.");
        return Back(returnUrl);
    }

    [HttpPost("/feed/{id:guid}/like")]
    public async Task<IActionResult> Like(Guid id, string? returnUrl)
    {
        // Scripts receive the new state as JSON; plain form posts return to the post.
        try
        {
            var result = await api.Save<LikeResult>(HttpMethod.Post, $"api/feed/{id}/like", new { });
            if (Request.Headers.Accept.Any(v => v?.Contains("application/json") == true))
                return Json(result);
        }
        catch (CareerException e)
        {
            if (Request.Headers.Accept.Any(v => v?.Contains("application/json") == true))
                return StatusCode(409, new { error = e.Message });
            TempData["Error"] = e.Message;
        }
        return Back(returnUrl, id);
    }

    public sealed record LikeResult(bool Liked, int Likes);

    [HttpPost("/feed/{id:guid}/comments")]
    public async Task<IActionResult> Comment(Guid id, string? body, string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 1000)
            TempData["Error"] = "Write a comment of up to 1,000 characters.";
        else
            await Run(() => api.Save<object>(HttpMethod.Post, $"api/feed/{id}/comments", new { body = body.Trim() }));
        return Back(returnUrl, id);
    }

    [HttpPost("/feed/comments/{id:guid}/delete")]
    public async Task<IActionResult> DeleteComment(Guid id, Guid postId, string? returnUrl)
    {
        await Run(() => api.Delete($"api/feed/comments/{id}"), "Comment deleted.");
        return Back(returnUrl, postId);
    }

    [HttpPost("/feed/{id:guid}/report")]
    public async Task<IActionResult> Report(Guid id, Guid? commentId, string? reason, string? details, string? returnUrl)
    {
        var text = string.Join(" — ", new[] { reason, details?.Trim() }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (reason == null || !ReportReasons.All.Contains(reason) || text.Length > 500)
            TempData["Error"] = "Choose a reason for the report.";
        else
            await Run(() => api.Save<object>(HttpMethod.Post, $"api/feed/{id}/report", new { reason = text, commentId }),
                "Thanks. The Placement Office will review your report.");
        return Back(returnUrl, id);
    }

    [HttpPost("/feed/follow/{employerId:guid}")]
    public async Task<IActionResult> Follow(Guid employerId, string? returnUrl)
    {
        await Run(() => api.Save<object>(HttpMethod.Post, $"api/feed/follow/{employerId}", new { }));
        return Back(returnUrl);
    }

    // ---------- Staff moderation ----------

    [HttpGet("/staff/feed"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Reports()
    {
        ViewData["Title"] = "Feed reports";
        ViewData["Portal"] = true;
        try
        {
            return View(await api.Get<List<FeedReportView>>("api/feed/reports") ?? []);
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<FeedReportView>()); }
    }

    [HttpPost("/staff/feed/{id:guid}/hide"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Hide(Guid id, Guid? commentId, bool hidden, string? reason)
    {
        var path = commentId is { } comment ? $"api/feed/comments/{comment}/moderate" : $"api/feed/{id}/moderate";
        await Run(() => api.Save<object>(HttpMethod.Post, path, new { hidden, reason }),
            hidden ? (commentId == null ? "Post hidden from the feed." : "Comment hidden.") : "Content restored.");
        return LocalRedirect("/staff/feed");
    }

    [HttpPost("/staff/feed/reports/{id:guid}/dismiss"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> Dismiss(Guid id)
    {
        await Run(() => api.Save<object>(HttpMethod.Post, $"api/feed/reports/{id}/dismiss", new { }), "Report dismissed; the content stays visible.");
        return LocalRedirect("/staff/feed");
    }
}
