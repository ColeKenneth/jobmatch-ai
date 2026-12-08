using JobMatchAI.Application.DTOs;

namespace JobMatchAI.Application.Services.Interfaces;

public interface IMatchingEngineService
{
    Task<XaiExplanation> EvaluateAlumniAsync(Guid userId, Guid jobPostingId, CancellationToken ct = default);
    Task<XaiExplanation> EvaluateMatchAsync(Guid studentId, Guid jobPostingId, CancellationToken ct = default);
    /// <summary>Every published vacancy scored for this student or alumnus, best match first.</summary>
    Task<IReadOnlyList<RankedMatch>> RankForUserAsync(Guid userId, CancellationToken ct = default);
}
