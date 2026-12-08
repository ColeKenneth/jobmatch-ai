namespace JobMatchAI.Application.DTOs
{
    /// <summary>
    /// A LinkedIn-style candidate profile. Visible to the candidate, and to employers the candidate applied to
    /// (without GWA). Applications lists only the viewer's own vacancies for an employer.
    /// </summary>
    public record CandidateProfileView(Guid UserId, string FullName, string Role, string Program, string? Headline, string? About,
        string? YearLevel, int? GraduationYear, decimal? Gwa,
        IReadOnlyList<CandidateSkillView> Skills, IReadOnlyList<CandidateCertificationView> Certifications,
        IReadOnlyList<CandidateExperienceView> Experience, bool HasResumeText, IReadOnlyList<CandidateApplicationView> Applications,
        string AcademicStatus = "Not verified")
    {
        public bool AcademicVerified => AcademicStatus == "Verified";
    }

    public record CandidateSkillView(string Name, int? Years, int? Proficiency);

    public record CandidateCertificationView(string Name, string Issuer, DateTime Issued, DateTime? Expires);

    public record CandidateExperienceView(string Company, string Position, DateOnly Start, DateOnly? End, bool Current, string? Responsibilities);

    public record CandidateApplicationView(Guid Id, string JobTitle, string Status, DateTime CreatedAt);
}
