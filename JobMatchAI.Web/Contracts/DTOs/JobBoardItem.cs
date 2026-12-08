namespace JobMatchAI.Application.DTOs
{
    /// <summary>Copy of the API's JobBoardItem: a published vacancy with its company and required skills.</summary>
    public record JobBoardItem(JobPostingDto Job, string CompanyName, string Industry, IReadOnlyList<SkillRef> RequiredSkills);

    public record SkillRef(Guid Id, string Name);
}
