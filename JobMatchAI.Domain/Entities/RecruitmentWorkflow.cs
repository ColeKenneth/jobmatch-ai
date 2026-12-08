namespace JobMatchAI.Domain.Entities;

public class RecruitmentApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CandidateUserId
    {
        get; set;
    }
    public Guid JobId
    {
        get; set;
    }
    public string CandidateName { get; set; } = "";
    public string CoverNote { get; set; } = "";
    public string? ResumeText
    {
        get; set;
    }
    public string Status { get; set; } = "Submitted";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
public class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerUserId
    {
        get; set;
    }
    public Guid? EmployerUserId
    {
        get; set;
    }
    public Guid? ApplicationId
    {
        get; set;
    }
    public string Subject { get; set; } = "";
    public string Kind { get; set; } = "Support";
    public string Status { get; set; } = "Open";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
public class InboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId
    {
        get; set;
    }
    public Guid SenderUserId
    {
        get; set;
    }
    public string SenderName { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class JobApproval
{
    public Guid JobId
    {
        get; set;
    }
    public bool Approved
    {
        get; set;
    }
    public string Note { get; set; } = "Pending staff review";
    public Guid ReviewedBy
    {
        get; set;
    }
    public DateTime ReviewedAt { get; set; } = DateTime.UtcNow;
}
public class EmployerVerification
{
    public Guid EmployerId
    {
        get; set;
    }
    public bool Verified
    {
        get; set;
    }
    public Guid ReviewedBy
    {
        get; set;
    }
    public DateTime ReviewedAt { get; set; } = DateTime.UtcNow;
}
public class WorkflowAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorUserId
    {
        get; set;
    }
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
