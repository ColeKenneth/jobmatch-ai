using JobMatchAI.Domain.Enums;

namespace JobMatchAI.Application.DTOs
{
    /// <summary>One published vacancy with the candidate's weighted match result.</summary>
    public record RankedMatch(Guid JobId, string Title, string CompanyName, string Location, EmploymentType EmploymentType,
        DateTime PostedDate, DateTime? Deadline, XaiExplanation Match);
}
