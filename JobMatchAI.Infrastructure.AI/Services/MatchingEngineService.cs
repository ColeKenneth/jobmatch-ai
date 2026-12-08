using JobMatchAI.Application.DTOs;
using JobMatchAI.Application.Services.Interfaces;
using JobMatchAI.Domain;
using JobMatchAI.Domain.Exceptions;
using JobMatchAI.Domain.Entities;
using System.Text.RegularExpressions;
using JobMatchAI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Infrastructure.AI.Services;

public class MatchingEngineService(AppDbContext context) : IMatchingEngineService
{
    /// <summary>
    /// What the formula needs to know about one candidate. Skills and years can depend on the vacancy
    /// (students' experience counts only on that vacancy's required skills).
    /// </summary>
    private sealed record CandidateFacts(string Program, Func<JobSkill, bool> KnowsSkill,
        Func<string, bool> HasCertificate, Func<JobPosting, double> Years, string Summary);

    public async Task<XaiExplanation> EvaluateMatchAsync(Guid studentId, Guid jobPostingId, CancellationToken ct = default)
    {
        var student = await context.Students.Include(s => s.StudentSkills).AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == studentId, ct)
            ?? throw new NotFoundException("Student profile not found.");
        var job = await LoadVacancyAsync(jobPostingId, DateTime.UtcNow, ct);
        return Compare(job, await StudentFactsAsync(student, ct));
    }

    public async Task<XaiExplanation> EvaluateAlumniAsync(Guid userId, Guid jobPostingId, CancellationToken ct = default)
    {
        var alumni = await context.Alumni.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct)
            ?? throw new NotFoundException("Complete your alumni profile before comparing vacancies.");
        var job = await LoadVacancyAsync(jobPostingId, DateTime.UtcNow, ct);
        return Compare(job, await AlumniFactsAsync(alumni, ct));
    }

    /// <summary>
    /// Scores every published vacancy for a student or alumnus with the same formula as the single comparison,
    /// best match first. Vacancies that specify no criteria are returned last with HasCriteria = false.
    /// </summary>
    public async Task<IReadOnlyList<RankedMatch>> RankForUserAsync(Guid userId, CancellationToken ct = default)
    {
        CandidateFacts facts;
        var student = await context.Students.Include(s => s.StudentSkills).AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, ct);
        if (student != null)
            facts = await StudentFactsAsync(student, ct);
        else
        {
            var alumni = await context.Alumni.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct)
                ?? throw new NotFoundException("Complete your profile to see ranked job matches.");
            facts = await AlumniFactsAsync(alumni, ct);
        }

        var jobs = await PublishedVacancies(DateTime.UtcNow)
            .Include(j => j.RequiredSkills).ThenInclude(s => s.Skill)
            .Include(j => j.Employer)
            .AsNoTracking()
            .ToListAsync(ct);
        return jobs
            .Select(job => new RankedMatch(job.Id, job.Title, job.Employer?.CompanyName ?? "", job.Location, job.EmploymentType,
                job.PostedDate, job.Deadline, Compare(job, facts)))
            .OrderByDescending(m => m.Match.HasCriteria)
            .ThenByDescending(m => m.Match.MatchScore)
            .ThenByDescending(m => m.PostedDate)
            .ToList();
    }

    private async Task<CandidateFacts> StudentFactsAsync(Student student, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var certificates = (await context.Certifications.AsNoTracking()
                .Where(c => c.StudentId == student.Id && c.DateIssued <= now && (c.ExpiryDate == null || c.ExpiryDate >= now))
                .Select(c => c.Name).ToListAsync(ct))
            .Select(name => name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var linked = student.StudentSkills.Select(s => s.SkillId).ToHashSet();
        return new CandidateFacts(student.Program, skill => linked.Contains(skill.SkillId), certificates.Contains,
            job =>
            {
                var requiredIds = job.RequiredSkills.Where(s => s.IsRequired).Select(s => s.SkillId).ToHashSet();
                return student.StudentSkills.Where(s => requiredIds.Count == 0 || requiredIds.Contains(s.SkillId))
                    .Select(s => s.YearsOfExperience ?? 0).DefaultIfEmpty(0).Max();
            },
            "Experience uses the highest recorded years on an eligible skill.");
    }

    private async Task<CandidateFacts> AlumniFactsAsync(Alumni alumni, CancellationToken ct)
    {
        var employment = await context.EmploymentHistories.AsNoTracking()
            .Where(e => e.AlumniId == alumni.Id).OrderBy(e => e.StartDate).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var coveredUntil = DateOnly.MinValue;
        var days = 0;
        foreach (var entry in employment)
        {
            var end = entry.IsCurrent || entry.EndDate == null || entry.EndDate > today ? today : entry.EndDate.Value;
            var start = entry.StartDate > coveredUntil ? entry.StartDate : coveredUntil;
            if (end <= start) continue;
            days += end.DayNumber - start.DayNumber;
            coveredUntil = end;
        }
        var resume = alumni.ResumeText ?? "";
        var profileSkills = alumni.SkillsSummary ?? "";
        // Each skill or certificate name is searched once, even when many vacancies ask for it.
        var mentioned = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool InResume(string term) => mentioned.TryGetValue("r:" + term, out var hit) ? hit : mentioned["r:" + term] = Mentions(resume, term);
        bool InProfile(string term) => mentioned.TryGetValue("p:" + term, out var hit) ? hit : mentioned["p:" + term] = Mentions(profileSkills, term);
        var years = days / 365.2425;
        return new CandidateFacts(alumni.Program,
            skill => InResume(skill.Skill!.Name) || InProfile(skill.Skill!.Name),
            InResume, _ => years,
            "Alumni skills use the profile and extracted résumé text. Certificate mentions are self-reported. Experience uses recorded employment dates without counting overlapping periods twice.");
    }

    private IQueryable<JobPosting> PublishedVacancies(DateTime now) => context.JobPostings
        .Where(j => j.IsActive
            && (j.Deadline == null || j.Deadline > now)
            && !j.Description.StartsWith("DEMO VACANCY.")
            && context.JobApprovals.Any(a => a.JobId == j.Id && a.Approved)
            && context.EmployerVerifications.Any(v => v.EmployerId == j.EmployerId && v.Verified));

    private async Task<JobPosting> LoadVacancyAsync(Guid jobPostingId, DateTime now, CancellationToken ct) =>
        await PublishedVacancies(now).Include(j => j.RequiredSkills).ThenInclude(s => s.Skill).AsNoTracking()
            .SingleOrDefaultAsync(j => j.Id == jobPostingId, ct)
        ?? throw new NotFoundException("Active internal vacancy not found.");

    private static bool Mentions(string text, string term) => !string.IsNullOrWhiteSpace(term)
        && Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(term.Trim())}(?![\p{{L}}\p{{N}}_])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static XaiExplanation Compare(JobPosting job, CandidateFacts candidate)
    {
        var required = job.RequiredSkills.Where(s => s.IsRequired).OrderBy(s => s.Skill!.Name).ToList();
        var matched = required.Where(candidate.KnowsSkill).Select(s => s.Skill!.Name).ToArray();
        var missing = required.Where(s => !candidate.KnowsSkill(s)).Select(s => s.Skill!.Name).ToArray();
        var programs = Criteria(job.Requirements, "Program:");
        var certifications = Criteria(job.Requirements, "Certifications:");
        var metCertificates = certifications.Count(candidate.HasCertificate);
        var minimumYears = Math.Max(0, job.MinExperienceYears);

        (string Name, int Weight, double Met, int Required)[] criteria =
        [
            ("Required skills", 50, matched.Length, required.Count),
            ("Program", 25, programs.Any(p => AcademicPrograms.SameProgram(p, candidate.Program)) ? 1 : 0, programs.Length == 0 ? 0 : 1),
            ("Certifications", 15, metCertificates, certifications.Length),
            ("Experience", 10, candidate.Years(job), minimumYears)
        ];
        var components = criteria.Select(c => Component(c.Name, c.Weight, c.Met, c.Required)).ToArray();
        // Criteria the vacancy does not specify are left out; the score is the share of the specified weight earned.
        var specifiedWeight = criteria.Where(c => c.Required > 0).Sum(c => c.Weight);
        var specifiedCount = criteria.Count(c => c.Required > 0);
        return new XaiExplanation
        {
            MatchScore = specifiedWeight == 0 ? 0 : Math.Round(components.Sum(c => c.Value) / specifiedWeight * 100, 2),
            HasCriteria = specifiedWeight > 0,
            FeatureContributions = components,
            Summary = specifiedWeight == 0
                ? "This vacancy does not specify required skills, programs, certifications or experience yet, so no match score can be calculated."
                : $"{candidate.Summary} The score covers the {specifiedCount} of 4 criteria this vacancy specifies.",
            Strengths = matched,
            Weaknesses = missing
        };
    }

    private static string[] Criteria(string requirements, string prefix) => requirements.Split('\n')
        .Select(line => line.Trim())
        .Where(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        .SelectMany(line => line[prefix.Length..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static FeatureContribution Component(string name, int weight, double matched, int required) => new()
    {
        FeatureName = name,
        Importance = weight / 100.0,
        Value = required == 0 ? 0 : Math.Round(weight * Math.Clamp(matched / (double)required, 0, 1), 2),
        IsSpecified = required > 0,
        HumanReadableImpact = required == 0 ? "Not specified by this vacancy, so it is not counted." : $"Recorded {matched:0.##} of {required} required."
    };
}
