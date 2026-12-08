using System.Security.Claims;
using JobMatchAI.Application.DTOs;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Controllers;

/// <summary>
/// LinkedIn-style news feed. Verified employers and the Placement Office post; everyone signed in can like,
/// comment, follow companies and report. Posts appear at once; staff hide reported content.
/// </summary>
[ApiController, Authorize, Route("api/feed"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("workflow")]
public class FeedController(AppDbContext db) : ControllerBase
{
    public const string PlacementOfficeName = "WCC Placement Office";
    private const int PageSize = 20;
    private const int CommentsShown = 20;

    private Guid Me => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool Staff => User.IsInRole("Admin") || User.IsInRole("PlacementOfficer");
    private void Audit(string action, Guid target) => db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = Me, Action = action, Target = target.ToString() });

    /// <summary>Posts from the Placement Office, and from employers that are still verified.</summary>
    private IQueryable<FeedPost> VisiblePosts() => db.FeedPosts.AsNoTracking()
        .Where(p => !p.Hidden && (p.EmployerId == null || db.EmployerVerifications.Any(v => v.EmployerId == p.EmployerId && v.Verified)));

    private IQueryable<JobPosting> PublishedJobs(DateTime now) => db.JobPostings.AsNoTracking()
        .Where(j => j.IsActive && (j.Deadline == null || j.Deadline > now)
            && db.JobApprovals.Any(a => a.JobId == j.Id && a.Approved)
            && db.EmployerVerifications.Any(v => v.EmployerId == j.EmployerId && v.Verified));

    [HttpGet]
    public async Task<ActionResult<IEnumerable<FeedPostView>>> Get([FromQuery] bool following = false, [FromQuery] Guid? employerId = null, [FromQuery] DateTime? before = null, CancellationToken ct = default)
    {
        var me = Me;
        var query = VisiblePosts();
        if (following)
        {
            var followed = db.CompanyFollows.Where(f => f.UserId == me).Select(f => f.EmployerId);
            query = query.Where(p => p.EmployerId != null && followed.Contains(p.EmployerId.Value));
        }
        if (employerId is { } company)
            query = query.Where(p => p.EmployerId == company);
        if (before is { } cursor)
            query = query.Where(p => p.CreatedAt < cursor);
        var posts = await query.OrderByDescending(p => p.CreatedAt).Take(PageSize).ToListAsync(ct);
        return Ok(await Describe(posts, ct));
    }

    private async Task<List<FeedPostView>> Describe(List<FeedPost> posts, CancellationToken ct)
    {
        var me = Me;
        var ids = posts.Select(p => p.Id).ToList();
        var employerIds = posts.Where(p => p.EmployerId != null).Select(p => p.EmployerId!.Value).Distinct().ToList();
        var employers = await db.Employers.AsNoTracking().Where(e => employerIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => (e.CompanyName, e.Industry), ct);
        var likes = await db.FeedReactions.Where(r => ids.Contains(r.PostId)).GroupBy(r => r.PostId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var liked = (await db.FeedReactions.Where(r => ids.Contains(r.PostId) && r.UserId == me).Select(r => r.PostId).ToListAsync(ct)).ToHashSet();
        var following = (await db.CompanyFollows.Where(f => f.UserId == me && employerIds.Contains(f.EmployerId)).Select(f => f.EmployerId).ToListAsync(ct)).ToHashSet();
        var comments = (await db.FeedComments.AsNoTracking().Where(c => ids.Contains(c.PostId) && !c.Hidden).OrderBy(c => c.CreatedAt).ToListAsync(ct))
            .GroupBy(c => c.PostId).ToDictionary(g => g.Key, g => g.ToList());
        var jobIds = posts.Where(p => p.JobId != null).Select(p => p.JobId!.Value).ToList();
        var jobs = await PublishedJobs(DateTime.UtcNow).Where(j => jobIds.Contains(j.Id))
            .ToDictionaryAsync(j => j.Id, j => new FeedJobView(j.Id, j.Title, j.Location, j.EmploymentType), ct);

        return posts.Select(p =>
        {
            var (name, industry) = p.EmployerId is { } employer && employers.TryGetValue(employer, out var e) ? e : (PlacementOfficeName, (string?)null);
            var thread = comments.GetValueOrDefault(p.Id) ?? [];
            return new FeedPostView(p.Id, p.EmployerId, name, p.EmployerId == null, industry, p.Body, p.CreatedAt,
                likes.GetValueOrDefault(p.Id), liked.Contains(p.Id), p.AuthorUserId == me,
                p.EmployerId is { } followed && following.Contains(followed),
                p.JobId is { } job ? jobs.GetValueOrDefault(job) : null,
                thread.Count,
                thread.TakeLast(CommentsShown).Select(c => new FeedCommentView(c.Id, c.AuthorName, c.Body, c.CreatedAt, c.AuthorUserId == me)).ToList());
        }).ToList();
    }

    [HttpPost]
    public async Task<IActionResult> Publish([FromBody] FeedPostInput input, CancellationToken ct)
    {
        var body = input.Body.Trim();
        if (body.Length == 0)
            return BadRequest(new { message = "Write something before posting." });
        Guid? employerId = null;
        if (User.IsInRole("Employer"))
        {
            var employer = await db.Employers.AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Me, ct);
            if (employer == null || !await db.EmployerVerifications.AnyAsync(v => v.EmployerId == employer.Id && v.Verified, ct))
                return Conflict(new { message = "Your company must be verified by the Placement Office before you can post." });
            employerId = employer.Id;
            if (input.JobId is { } job && !await PublishedJobs(DateTime.UtcNow).AnyAsync(j => j.Id == job && j.EmployerId == employer.Id, ct))
                return BadRequest(new { message = "Attach one of your published vacancies." });
        }
        else if (!Staff)
            return Forbid();
        else if (input.JobId != null)
            return BadRequest(new { message = "Placement Office posts cannot attach a vacancy." });

        var post = new FeedPost { AuthorUserId = Me, EmployerId = employerId, Body = body, JobId = employerId == null ? null : input.JobId };
        db.FeedPosts.Add(post);
        Audit("Feed post published", post.Id);
        await db.SaveChangesAsync(ct);
        return Ok(new { post.Id });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var post = await db.FeedPosts.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (post == null)
            return NotFound();
        if (post.AuthorUserId != Me)
            return Forbid();
        db.FeedPosts.Remove(post);
        Audit("Feed post deleted by author", id);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/like")]
    public async Task<IActionResult> Like(Guid id, CancellationToken ct)
    {
        if (!await VisiblePosts().AnyAsync(p => p.Id == id, ct))
            return NotFound();
        var existing = await db.FeedReactions.FindAsync([id, Me], ct);
        if (existing == null)
            db.FeedReactions.Add(new FeedReaction { PostId = id, UserId = Me });
        else
            db.FeedReactions.Remove(existing);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { /* A double click raced the same toggle; the current state is returned below. */ }
        return Ok(new { liked = existing == null, likes = await db.FeedReactions.CountAsync(r => r.PostId == id, ct) });
    }

    [HttpPost("{id:guid}/comments")]
    public async Task<IActionResult> Comment(Guid id, [FromBody] FeedCommentInput input, CancellationToken ct)
    {
        if (!await VisiblePosts().AnyAsync(p => p.Id == id, ct))
            return NotFound();
        var body = input.Body.Trim();
        if (body.Length == 0)
            return BadRequest(new { message = "Write a comment first." });
        var account = await db.Users.AsNoTracking().SingleAsync(u => u.Id == Me, ct);
        // Employers comment as their company, so candidates know who is replying.
        var name = account.FullName;
        if (User.IsInRole("Employer") && await db.Employers.AsNoTracking().Where(e => e.UserId == Me).Select(e => e.CompanyName).FirstOrDefaultAsync(ct) is string company)
            name = company;
        else if (Staff)
            name = PlacementOfficeName;
        var comment = new FeedComment { PostId = id, AuthorUserId = Me, AuthorName = name, Body = body };
        db.FeedComments.Add(comment);
        await db.SaveChangesAsync(ct);
        return Ok(new { comment.Id });
    }

    [HttpDelete("comments/{id:guid}")]
    public async Task<IActionResult> DeleteComment(Guid id, CancellationToken ct)
    {
        var comment = await db.FeedComments.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (comment == null)
            return NotFound();
        if (comment.AuthorUserId != Me)
            return Forbid();
        db.FeedComments.Remove(comment);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/report")]
    public async Task<IActionResult> Report(Guid id, [FromBody] FeedReportInput input, CancellationToken ct)
    {
        var post = await VisiblePosts().SingleOrDefaultAsync(p => p.Id == id, ct);
        if (post == null)
            return NotFound();
        if (input.CommentId is { } commentId)
        {
            var comment = await db.FeedComments.AsNoTracking().SingleOrDefaultAsync(c => c.Id == commentId && c.PostId == id && !c.Hidden, ct);
            if (comment == null)
                return NotFound();
            if (comment.AuthorUserId == Me)
                return BadRequest(new { message = "You cannot report your own comment." });
        }
        else if (post.AuthorUserId == Me)
            return BadRequest(new { message = "You cannot report your own post." });
        if (await db.FeedReports.AnyAsync(r => r.PostId == id && r.CommentId == input.CommentId && r.ReporterUserId == Me, ct))
            return Conflict(new { message = "You have already reported this. The Placement Office will review it." });
        var report = new FeedReport { PostId = id, CommentId = input.CommentId, ReporterUserId = Me, Reason = input.Reason.Trim() };
        db.FeedReports.Add(report);
        Audit(input.CommentId == null ? "Feed post reported" : "Feed comment reported", report.Id);
        await db.SaveChangesAsync(ct);
        return Ok(new { report.Id });
    }

    [HttpPost("follow/{employerId:guid}")]
    public async Task<IActionResult> Follow(Guid employerId, CancellationToken ct)
    {
        if (!await db.EmployerVerifications.AnyAsync(v => v.EmployerId == employerId && v.Verified, ct))
            return NotFound();
        var existing = await db.CompanyFollows.FindAsync([employerId, Me], ct);
        if (existing == null)
            db.CompanyFollows.Add(new CompanyFollow { EmployerId = employerId, UserId = Me });
        else
            db.CompanyFollows.Remove(existing);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { /* Concurrent toggle; report the stored state. */ }
        return Ok(new { following = await db.CompanyFollows.AnyAsync(f => f.EmployerId == employerId && f.UserId == Me, ct) });
    }

    /// <summary>Verified companies, followed ones first, then the most active.</summary>
    [HttpGet("companies")]
    public async Task<ActionResult<IEnumerable<FeedCompanyView>>> Companies(CancellationToken ct)
    {
        var me = Me;
        var rows = await db.Employers.AsNoTracking()
            .Where(e => e.UserId != me && db.EmployerVerifications.Any(v => v.EmployerId == e.Id && v.Verified))
            .Select(e => new FeedCompanyView(e.Id, e.CompanyName, e.Industry,
                db.FeedPosts.Count(p => p.EmployerId == e.Id && !p.Hidden),
                db.CompanyFollows.Any(f => f.EmployerId == e.Id && f.UserId == me)))
            .ToListAsync(ct);
        return Ok(rows.OrderByDescending(c => c.Following).ThenByDescending(c => c.Posts).ThenBy(c => c.CompanyName).Take(30));
    }

    // ---------- Moderation (Placement Office and Admin) ----------

    [HttpGet("reports"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<ActionResult<IEnumerable<FeedReportView>>> Reports(CancellationToken ct)
    {
        var reports = await db.FeedReports.AsNoTracking().Where(r => !r.Resolved).OrderBy(r => r.CreatedAt).Take(200).ToListAsync(ct);
        var postIds = reports.Select(r => r.PostId).Distinct().ToList();
        var posts = await db.FeedPosts.AsNoTracking().Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var commentIds = reports.Where(r => r.CommentId != null).Select(r => r.CommentId!.Value).ToList();
        var comments = await db.FeedComments.AsNoTracking().Where(c => commentIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var employerIds = posts.Values.Where(p => p.EmployerId != null).Select(p => p.EmployerId!.Value).Distinct().ToList();
        var employers = await db.Employers.AsNoTracking().Where(e => employerIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.CompanyName, ct);
        static string Preview(string text) => text.Length > 280 ? text[..280] + "…" : text;
        return Ok(reports.Where(r => posts.ContainsKey(r.PostId)).Select(r =>
        {
            var post = posts[r.PostId];
            if (r.CommentId is { } commentId && comments.TryGetValue(commentId, out var comment))
                return new FeedReportView(r.Id, r.PostId, r.CommentId, r.Reason, r.CreatedAt, comment.AuthorName, Preview(comment.Body), comment.Hidden);
            var author = post.EmployerId is { } employer ? employers.GetValueOrDefault(employer, "Employer") : PlacementOfficeName;
            return new FeedReportView(r.Id, r.PostId, r.CommentId, r.Reason, r.CreatedAt, author, Preview(post.Body), post.Hidden);
        }));
    }

    [HttpPost("{id:guid}/moderate"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> ModeratePost(Guid id, [FromBody] FeedModerationInput input, CancellationToken ct)
    {
        var post = await db.FeedPosts.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (post == null)
            return NotFound();
        post.Hidden = input.Hidden;
        post.HiddenReason = input.Hidden ? input.Reason?.Trim() : null;
        await db.FeedReports.Where(r => r.PostId == id && r.CommentId == null && !r.Resolved).ExecuteUpdateAsync(s => s.SetProperty(r => r.Resolved, true), ct);
        Audit(input.Hidden ? "Feed post hidden" : "Feed post restored", id);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("comments/{id:guid}/moderate"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> ModerateComment(Guid id, [FromBody] FeedModerationInput input, CancellationToken ct)
    {
        var comment = await db.FeedComments.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (comment == null)
            return NotFound();
        comment.Hidden = input.Hidden;
        await db.FeedReports.Where(r => r.CommentId == id && !r.Resolved).ExecuteUpdateAsync(s => s.SetProperty(r => r.Resolved, true), ct);
        Audit(input.Hidden ? "Feed comment hidden" : "Feed comment restored", id);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("reports/{id:guid}/dismiss"), Authorize(Roles = "Admin,PlacementOfficer")]
    public async Task<IActionResult> DismissReport(Guid id, CancellationToken ct)
    {
        var report = await db.FeedReports.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (report == null)
            return NotFound();
        report.Resolved = true;
        Audit("Feed report dismissed", id);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
