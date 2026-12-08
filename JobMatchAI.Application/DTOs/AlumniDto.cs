using System.ComponentModel.DataAnnotations;

namespace JobMatchAI.Application.DTOs
{
    public record AlumniDto : IValidatableObject
    {
        public Guid Id { get; init; }

        public Guid UserId { get; init; }

        [Required(ErrorMessage = "Program name is required.")]
        [StringLength(100, ErrorMessage = "Program name cannot exceed 100 characters.")]
        public string Program { get; init; } = string.Empty;

        [Range(1000, 9999, ErrorMessage = "Enter a four-digit graduation year.")]
        public int GraduationYear { get; init; }

        [StringLength(100, ErrorMessage = "Current employer cannot exceed 100 characters.")]
        public string? CurrentEmployer { get; init; }

        [StringLength(50, ErrorMessage = "Current position cannot exceed 50 characters.")]
        public string? CurrentPosition { get; init; }

        [StringLength(2000)]
        public string? SkillsSummary { get; init; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (GraduationYear > DateTime.UtcNow.AddHours(8).Year)
                yield return new ValidationResult("Year graduated cannot be in the future.", [nameof(GraduationYear)]);
        }
    }
}
