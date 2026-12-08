namespace JobMatchAI.Domain.Entities;

/// <summary>
/// A news-feed post by a verified employer (EmployerId set) or by the Placement Office (EmployerId null).
/// Posts appear at once; reported posts can be hidden by staff.
/// </summary>
public class FeedPost
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AuthorUserId { get; set; }
    public Guid? EmployerId { get; set; }
    public string Body { get; set; } = "";
    /// <summary>Optional vacancy attached to the post; it must be the employer's own published vacancy.</summary>
    public Guid? JobId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool Hidden { get; set; }
    public string? HiddenReason { get; set; }
}

/// <summary>One "like" per person per post.</summary>
public class FeedReaction
{
    public Guid PostId { get; set; }
    public Guid UserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class FeedComment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PostId { get; set; }
    public Guid AuthorUserId { get; set; }
    public string AuthorName { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool Hidden { get; set; }
}

/// <summary>A report about a post, or about one of its comments when CommentId is set.</summary>
public class FeedReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PostId { get; set; }
    public Guid? CommentId { get; set; }
    public Guid ReporterUserId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool Resolved { get; set; }
}

/// <summary>A person following a company's posts.</summary>
public class CompanyFollow
{
    public Guid EmployerId { get; set; }
    public Guid UserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
