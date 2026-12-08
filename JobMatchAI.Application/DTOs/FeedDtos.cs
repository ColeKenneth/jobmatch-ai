using System.ComponentModel.DataAnnotations;
using JobMatchAI.Domain.Enums;

namespace JobMatchAI.Application.DTOs
{
    public record FeedPostView(Guid Id, Guid? EmployerId, string AuthorName, bool FromPlacementOffice, string? Industry,
        string Body, DateTime CreatedAt, int Likes, bool LikedByMe, bool Mine, bool FollowingAuthor,
        FeedJobView? Job, int CommentCount, IReadOnlyList<FeedCommentView> Comments);

    public record FeedJobView(Guid Id, string Title, string Location, EmploymentType EmploymentType);

    public record FeedCommentView(Guid Id, string AuthorName, string Body, DateTime CreatedAt, bool Mine);

    public record FeedCompanyView(Guid EmployerId, string CompanyName, string Industry, int Posts, bool Following);

    public record FeedReportView(Guid Id, Guid PostId, Guid? CommentId, string Reason, DateTime CreatedAt,
        string AuthorName, string ContentPreview, bool ContentHidden);

    public record FeedPostInput([Required, StringLength(3000, MinimumLength = 1)] string Body, Guid? JobId);

    public record FeedCommentInput([Required, StringLength(1000, MinimumLength = 1)] string Body);

    public record FeedReportInput([Required, StringLength(500, MinimumLength = 5)] string Reason, Guid? CommentId);

    public record FeedModerationInput(bool Hidden, [StringLength(300)] string? Reason);
}
