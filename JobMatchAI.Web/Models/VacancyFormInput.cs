using JobMatchAI.Application.DTOs;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace JobMatchAI.Web.Models;

/// <summary>Matching fields posted with the vacancy create and edit forms.</summary>
public sealed class VacancyFormInput
{
    public List<Guid> RequiredSkillIds { get; set; } = [];
    public List<string> Programs { get; set; } = [];
    public string? OtherPrograms { get; set; }
    public string? RequiredCertifications { get; set; }

    /// <summary>
    /// Validates the matching fields, folds programs and certifications into Requirements and returns
    /// the vacancy to save plus the catalog skill IDs to require.
    /// </summary>
    public (JobPostingDto Job, IReadOnlyCollection<Guid> Skills) Apply(JobPostingDto input, IReadOnlyCollection<SkillDto> catalog, ModelStateDictionary state)
    {
        var criteria = new VacancyCriteria(input.Requirements ?? "",
            VacancyCriteria.ProgramsFrom(Programs, OtherPrograms),
            VacancyCriteria.SplitList(RequiredCertifications));
        var requirements = criteria.Compose();
        // Requirements may be blank when programs or certifications supply the criteria.
        state.Remove(nameof(JobPostingDto.Requirements));
        if (requirements.Length == 0)
            state.AddModelError(nameof(JobPostingDto.Requirements), "Enter the qualifications, or choose accepted programs or certifications.");
        else if (requirements.Length > 1000)
            state.AddModelError(nameof(JobPostingDto.Requirements), "Keep qualifications, programs and certifications within 1,000 characters in total.");

        var known = catalog.Select(skill => skill.Id).ToHashSet();
        var skills = RequiredSkillIds.Where(known.Contains).Distinct().ToList();
        if (skills.Count != RequiredSkillIds.Distinct().Count())
            state.AddModelError(nameof(RequiredSkillIds), "One of the selected skills is no longer in the catalog. Review the required skills.");
        if (skills.Count > VacancyCriteria.MaxRequiredSkills)
            state.AddModelError(nameof(RequiredSkillIds), $"Choose up to {VacancyCriteria.MaxRequiredSkills} required skills.");
        return (input with { Requirements = requirements }, skills);
    }
}
