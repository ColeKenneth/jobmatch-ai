using JobMatchAI.Application.Services.Interfaces;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace JobMatchAI.Application.Services.Implementations;

public class SkillNormalizationService(ILogger<SkillNormalizationService> logger, AppDbContext context) : ISkillNormalizationService
{
    public async Task NormalizeAndLinkSkillAsync(Guid studentId, IEnumerable<string> rawSkillNames, CancellationToken ct = default)
    {
        await using var transaction = context.Database.CurrentTransaction == null
            ? await context.Database.BeginTransactionAsync(ct) : null;
        var student = await context.Students
            .Include(s => s.StudentSkills)
            .FirstOrDefaultAsync(s => s.Id == studentId, ct);

        if (student == null) return;

        var linkedSkillIds = student.StudentSkills.Select(link => link.SkillId).ToHashSet();
        var skillNames = rawSkillNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal);

        foreach (var skillName in skillNames)
        {
            var canonicalSkill = await context.Skills
                .FirstOrDefaultAsync(skill => skill.Name.ToLower() == skillName, ct);

            if (canonicalSkill == null)
            {
                canonicalSkill = new Skill { Name = skillName, Category = JobMatchAI.Domain.Enums.Category.Technical };
                context.Skills.Add(canonicalSkill);
            }

            if (!linkedSkillIds.Add(canonicalSkill.Id)) continue;

            context.StudentSkills.Add(new StudentSkill
            {
                StudentId = student.Id,
                SkillId = canonicalSkill.Id,
                ProficiencyLevel = 2
            });
        }

        await context.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        logger.LogInformation("Normalized and linked skills for student {StudentId}", studentId);
    }
}