namespace JobMatchAI.Application.DTOs
{
    /// <summary>A published vacancy with the details a job list needs: company and required skills.</summary>
    public record JobBoardItem(JobPostingDto Job, string CompanyName, string Industry, IReadOnlyList<SkillRef> RequiredSkills);

    public record SkillRef(Guid Id, string Name);
}
