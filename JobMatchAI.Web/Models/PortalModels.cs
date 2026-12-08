using System.ComponentModel.DataAnnotations;
using JobMatchAI.Application.DTOs;
using JobMatchAI.Domain.Enums;
namespace JobMatchAI.Web.Models;

public class CatalogModel
{
    public JobMatchAI.Web.Services.ExternalCatalog? External { get; set; }
    public string Query { get; set; } = "";
    public string? Error { get; set; }
    public List<JobPostingDto> Jobs { get; set; } = [];
    public List<SkillDto> Skills { get; set; } = [];
    public List<EmployerDto> Employers { get; set; } = [];
    public string? Filter { get; set; }

    // Job board
    public List<JobBoardItem> Board { get; set; } = [];
    public string Where { get; set; } = "";
    public string? ProgramFilter { get; set; }
    public string Sort { get; set; } = "newest";
    public JobBoardItem? Selected { get; set; }
    /// <summary>The signed-in student's linked skills, used for "you have 2 of 3 skills" badges.</summary>
    public IReadOnlySet<Guid>? MySkills { get; set; }
    public bool ShowAllRemote { get; set; }
    public int HiddenRemote { get; set; }
    /// <summary>The signed-in candidate's weighted match score per vacancy (only vacancies with criteria).</summary>
    public IReadOnlyDictionary<Guid, double>? MatchScores { get; set; }
    public double? ScoreFor(Guid jobId) => MatchScores != null && MatchScores.TryGetValue(jobId, out var score) ? score : null;

    /// <summary>Builds /jobs links that keep the current search, filters and sort.</summary>
    public string JobsUrl(Guid? selected = null, bool? allRemote = null)
    {
        var query = new List<string>();
        void Add(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) query.Add($"{key}={Uri.EscapeDataString(value)}"); }
        Add("q", Query); Add("where", Where); Add("type", Filter); Add("program", ProgramFilter ?? "all");
        if (Sort != "newest") Add("sort", Sort);
        if (allRemote ?? ShowAllRemote) Add("remote", "all");
        if (selected is { } id) Add("id", id.ToString());
        return "/jobs" + (query.Count == 0 ? "" : "?" + string.Join("&", query)) + (selected is { } anchor ? "#job-" + anchor : "");
    }
}
/// <summary>PanelHref opens the job in the list's side panel on wide screens; Href is the full job page.</summary>
public sealed record JobCardView(JobBoardItem Item, IReadOnlySet<Guid>? MySkills, bool Selected, string Href, string? PanelHref = null, double? Score = null);
public sealed record JobDetailView(JobPostingDto Job, string? CompanyName, string? Industry, IReadOnlyList<SkillRef> Skills, IReadOnlySet<Guid>? MySkills, bool Panel, double? Score = null, bool Published = false);
public class LoginForm
{
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
}
/// <summary>The two-step forgot-password form: email first, then the emailed code and a new password.</summary>
public class ResetPasswordForm
{
    [Required, EmailAddress, StringLength(255)] public string Email { get; set; } = "";
    [Required(ErrorMessage = "Request a code first.")] public string VerificationId { get; set; } = "";
    [Required(ErrorMessage = "Enter the six-digit code from your email."), RegularExpression(@"^\d{6}$", ErrorMessage = "The code has six digits.")] public string VerificationCode { get; set; } = "";
    [Required(ErrorMessage = "Enter a new password."), StringLength(100, MinimumLength = 8, ErrorMessage = "Use at least 8 characters."), DataType(DataType.Password)] public string NewPassword { get; set; } = "";
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords don't match."), DataType(DataType.Password)] public string ConfirmPassword { get; set; } = "";
    public bool CodeSent => !string.IsNullOrEmpty(VerificationId);
}
public class RegisterForm
{
    [StringLength(100)] public string? Program { get; set; }
    [Range(typeof(bool), "true", "true", ErrorMessage="Read and acknowledge the privacy notice.")] public bool PrivacyAccepted { get; set; }
    [Required] public string VerificationId { get; set; } = "";
    [Required, RegularExpression(@"^[0-9]{6}$", ErrorMessage="Enter the six-digit email code.")] public string VerificationCode { get; set; } = "";
    [Required, StringLength(100)] public string FirstName { get; set; } = "";
    [StringLength(100)] public string? MiddleName { get; set; }
    [Required, StringLength(100)] public string LastName { get; set; } = "";
    [Required, EmailAddress, StringLength(255)] public string Email { get; set; } = "";
    [Required, StringLength(100, MinimumLength = 8), DataType(DataType.Password)] public string Password { get; set; } = "";
    [Required, Compare(nameof(Password)), DataType(DataType.Password)] public string ConfirmPassword { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.Student;
}
public class WorkspaceModel
{
    public List<ApplicationRow> Applications { get; set; } = [];
    public List<ConversationRow> Conversations { get; set; } = [];
    public EmployerDto? Company { get; set; }
    public AlumniDto? Alumni { get; set; }

    public StudentDto? Student { get; set; }
    public string? DraftResumeText { get; set; }
    public List<StudentSkillDto> StudentSkills { get; set; } = [];
    public List<SkillDto> Skills { get; set; } = [];
    public List<CertificationDto> Certifications { get; set; } = [];
    public List<PlacementRecordDto> Placements { get; set; } = [];
    public Guid? SelectedJobId { get; set; }
    public XaiExplanation? Comparison { get; set; }
    public string? MatchType { get; set; }
    public bool CourseOnly { get; set; }
    /// <summary>Every published vacancy scored for this candidate, best first (null when the profile is missing).</summary>
    public List<RankedMatch>? Ranked { get; set; }
    public List<JobPostingDto> Jobs { get; set; } = [];
    public string? Error { get; set; }
    public EmployerStatus? EmployerStatus { get; set; }
    public bool HasAlumniResume { get; set; }
    public int EmploymentRecords { get; set; }

    /// <summary>Profile-strength checklist for the dashboard, in the order people should do them.</summary>
    public List<NextStep> Steps { get; set; } = [];
    public int StrengthPercent => Steps.Count == 0 ? 0 : (int)Math.Round(100.0 * Steps.Count(s => s.Done) / Steps.Count);
}
public record EmployerStatus(bool Verified, List<Guid> ApprovedJobIds);

/// <summary>A candidate profile page: Own is the candidate viewing themselves (with edit links).</summary>
public sealed record CandidateProfilePage(CandidateProfileView? Profile, bool Own);

/// <summary>Plain-language bands for a weighted match score.</summary>
public static class MatchBands
{
    public static (string Label, string Css) Of(double score) => score switch
    {
        >= 70 => ("Strong match", "strong"),
        >= 40 => ("Partial match", "partial"),
        _ => ("Low match", "low")
    };
}

public sealed class FeedPageModel
{
    public List<FeedPostView> Posts { get; set; } = [];
    public List<FeedCompanyView> Companies { get; set; } = [];
    public List<JobBoardItem> Jobs { get; set; } = [];
    /// <summary>"all" or "following".</summary>
    public string Filter { get; set; } = "all";
    public Guid? EmployerFilter { get; set; }
    public string? EmployerFilterName { get; set; }
    public bool CanPost { get; set; }
    /// <summary>Why the composer is unavailable to an employer, if it is.</summary>
    public string? PostBlockedReason { get; set; }
    /// <summary>The employer's own published vacancies, which can be attached to a post.</summary>
    public List<JobBoardItem> MyJobs { get; set; } = [];
    public IReadOnlySet<Guid>? MySkills { get; set; }
    public IReadOnlyDictionary<Guid, double>? MatchScores { get; set; }
    public DateTime? NextBefore { get; set; }
    public string? Error { get; set; }
}

/// <summary>Reasons offered when reporting a post or comment (LinkedIn-style choices).</summary>
public static class ReportReasons
{
    public static readonly IReadOnlyList<string> All =
    [
        "Asks for a fee or payment",
        "Scam, fake job or misleading offer",
        "Asks for personal or financial information",
        "Harassment or hateful content",
        "Spam or off-topic"
    ];
}
public record NextStep(string Title, string Detail, bool Done, string? Href = null, string? Action = null);
public record ChatTurn(string Role, string Text);
public class AssistantModel
{
    public bool Configured { get; set; }
    public List<ChatTurn> Messages { get; set; } = [];
    public bool Consent { get; set; }
}
public record ChatRequest(string? Message, string? Consent);
