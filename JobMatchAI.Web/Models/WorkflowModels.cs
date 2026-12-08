using System.ComponentModel.DataAnnotations;
namespace JobMatchAI.Web.Models;

public record ApplicationRow(Guid Id, Guid JobId, string JobTitle, string CandidateName, string CoverNote, string Status, DateTime CreatedAt, DateTime UpdatedAt, Guid? ConversationId, string? ResumeText = null, Guid? CandidateUserId = null, string? AcademicStatus = null);
public record ConversationRow(Guid Id, Guid OwnerUserId, Guid? EmployerUserId, Guid? ApplicationId, string Subject, string Kind, string Status, DateTime UpdatedAt);
public record MessageRow(Guid Id, Guid ConversationId, Guid SenderUserId, string SenderName, string Body, DateTime CreatedAt);
public record ThreadModel(ConversationRow Conversation, List<MessageRow> Messages);
public class SupportForm
{
    [Required, StringLength(150, MinimumLength = 3)] public string Subject { get; set; } = "";
    [Required, StringLength(4000, MinimumLength = 10)] public string Message { get; set; } = "";
    [StringLength(6000)]
    public string? AiExcerpt
    {
        get; set;
    }
    public bool ShareAiExcerpt
    {
        get; set;
    }
}
public record StaffJob(Guid Id, string Title, Guid EmployerId, string CompanyName, bool IsActive, bool Approved);
public record StaffCompany(Guid Id, string CompanyName, string Industry, bool Verified);
public record AuditRow(Guid Id, Guid ActorUserId, string Action, string Target, DateTime CreatedAt);
public class StaffModel
{
    public int Users
    {
        get; set;
    }
    public int Students
    {
        get; set;
    }
    public int Alumni
    {
        get; set;
    }
    public int Applications
    {
        get; set;
    }
    public int OpenSupport
    {
        get; set;
    }
    public List<StaffJob> Jobs { get; set; } = []; public List<StaffCompany> Employers { get; set; } = []; public List<AuditRow> Audit { get; set; } = [];
    public string? Error
    {
        get; set;
    }
}

public record AlumniResumeModel(string? ResumeFilePath, string? ResumeText);
