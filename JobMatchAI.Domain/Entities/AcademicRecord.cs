using JobMatchAI.Domain.Enums;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace JobMatchAI.Domain.Entities
{
    /// <summary>
    /// One row of the registrar's official roster, uploaded by the Placement Office. Student and alumni profiles
    /// are checked against it so academic details (program, year level, graduation date, GWA) can't be made up.
    /// </summary>
    [Table("academic_records")]
    public class AcademicRecord
    {
        [Key, Column("id")]
        public Guid Id { get; init; } = Guid.NewGuid();

        /// <summary>Upper-case Student ID, e.g. 22-QC12345. Unique.</summary>
        [Column("student_id_number", TypeName = "varchar(30)")]
        public string StudentIdNumber { get; set; } = string.Empty;

        [Column("first_name", TypeName = "varchar(100)")]
        public string FirstName { get; set; } = string.Empty;

        [Column("last_name", TypeName = "varchar(100)")]
        public string LastName { get; set; } = string.Empty;

        [Column("program", TypeName = "varchar(100)")]
        public string Program { get; set; } = string.Empty;

        /// <summary>Null for graduates.</summary>
        [Column("year_level", TypeName = "varchar(20)")]
        public YearLevel? YearLevel { get; set; }

        /// <summary>Actual date for graduates; expected date for enrolled students.</summary>
        [Column("graduation_date", TypeName = "date")]
        public DateOnly? GraduationDate { get; set; }

        [Column("gwa", TypeName = "decimal(3,2)")]
        public decimal? Gwa { get; set; }

        [Column("graduated")]
        public bool Graduated { get; set; }

        [Column("uploaded_at")]
        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    }
}
