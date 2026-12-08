using JobMatchAI.Domain;

namespace JobMatchAI.Web.Models;

/// <summary>
/// Matching criteria stored inside a vacancy's Requirements text. The API's matching engine reads
/// the "Program:" and "Certifications:" lines; everything else is free-text qualifications.
/// </summary>
public sealed record VacancyCriteria(string Notes, IReadOnlyList<string> Programs, IReadOnlyList<string> Certifications)
{
    public const string ProgramPrefix = "Program:";
    public const string CertificationPrefix = "Certifications:";
    public const int MaxRequiredSkills = 15;

    public static VacancyCriteria Parse(string? requirements)
    {
        var notes = new List<string>();
        var programs = new List<string>();
        var certifications = new List<string>();
        foreach (var raw in (requirements ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith(ProgramPrefix, StringComparison.OrdinalIgnoreCase))
                programs.AddRange(SplitList(line[ProgramPrefix.Length..]));
            else if (line.StartsWith(CertificationPrefix, StringComparison.OrdinalIgnoreCase))
                certifications.AddRange(SplitList(line[CertificationPrefix.Length..]));
            else
                notes.Add(raw.TrimEnd());
        }
        return new(string.Join("\n", notes).Trim(), Distinct(programs), Distinct(certifications));
    }

    /// <summary>Builds the Requirements text. Program and certification lines come first, then the notes.</summary>
    public string Compose()
    {
        var lines = new List<string>();
        if (Programs.Count > 0)
            lines.Add(ProgramPrefix + " " + string.Join("; ", Programs));
        if (Certifications.Count > 0)
            lines.Add(CertificationPrefix + " " + string.Join("; ", Certifications));
        if (!string.IsNullOrWhiteSpace(Notes))
            lines.Add(Notes.Trim());
        return string.Join("\n", lines);
    }

    /// <summary>Combines the checked program codes with any other programs typed by the employer.</summary>
    public static IReadOnlyList<string> ProgramsFrom(IEnumerable<string>? checkedCodes, string? otherPrograms) =>
        Distinct((checkedCodes ?? []).Where(code => AcademicPrograms.KnownCode(code) == code)
            .Concat(SplitList(otherPrograms)));

    public static IReadOnlyList<string> SplitList(string? text) =>
        (text ?? "").Split([';', '\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(item => item.Length <= 100).ToList();

    /// <summary>Programs that are not in the listed WCC programs, for the "other programs" field.</summary>
    public string OtherPrograms => string.Join("; ", Programs.Where(p => AcademicPrograms.KnownCode(p) == null));

    public bool HasProgram(string code) => Programs.Any(p => AcademicPrograms.KnownCode(p) == code);

    private static List<string> Distinct(IEnumerable<string> items) =>
        items.Select(item => item.Trim()).Where(item => item.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>What the vacancy criteria partial needs to render.</summary>
public sealed record VacancyCriteriaForm(VacancyCriteria Criteria, IReadOnlyList<JobMatchAI.Application.DTOs.SkillDto> Catalog, IReadOnlySet<Guid> SelectedSkills);
