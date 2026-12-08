using JobMatchAI.Domain.Enums;

namespace JobMatchAI.Application.DTOs
{
    // Copies of the API's feed records (Backend/JobMatchAI.Application/DTOs/FeedDtos.cs).
    public record FeedPostView(Guid Id, Guid? EmployerId, string AuthorName, bool FromPlacementOffice, string? Industry,
        string Body, DateTime CreatedAt, int Likes, bool LikedByMe, bool Mine, bool FollowingAuthor,
        FeedJobView? Job, int CommentCount, IReadOnlyList<FeedCommentView> Comments);

    public record FeedJobView(Guid Id, string Title, string Location, EmploymentType EmploymentType);

    public record FeedCommentView(Guid Id, string AuthorName, string Body, DateTime CreatedAt, bool Mine);

    public record FeedCompanyView(Guid EmployerId, string CompanyName, string Industry, int Posts, bool Following);

    public record FeedReportView(Guid Id, Guid PostId, Guid? CommentId, string Reason, DateTime CreatedAt,
        string AuthorName, string ContentPreview, bool ContentHidden);
}
