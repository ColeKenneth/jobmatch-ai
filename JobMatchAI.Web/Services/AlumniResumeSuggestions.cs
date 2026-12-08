using System.Text.RegularExpressions;
using JobMatchAI.Application.DTOs;
using JobMatchAI.Domain;
namespace JobMatchAI.Web.Services;
public static class AlumniResumeSuggestions
{
    public static AlumniDto FillMissing(AlumniDto profile, string? text, string? registeredName, int currentYear)
    {
        if (string.IsNullOrWhiteSpace(text) || ResumeReview.NameDiffers(ResumeReview.NameCandidate(text), registeredName)) return profile;
        var sections = ResumeReview.Extract(text);
        var education = string.Join("\n", sections["Education"]);
        var programs = AcademicPrograms.All.Where(p => p.Code != "OTHER" && (Regex.IsMatch(education, @"(?<![\p{L}\p{N}])" + Regex.Escape(p.Code) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase) || education.Contains(p.Name, StringComparison.OrdinalIgnoreCase) || (p.Name.StartsWith("BS ") && education.Contains("Bachelor of Science in " + p.Name[3..], StringComparison.OrdinalIgnoreCase)))).ToList();
        var years = Regex.Matches(education, @"(?im)^\s*(?:graduated|graduation year|year graduated|date graduated|class of)\s*[:–-]?\s*((?:19|20)\d{2})\b").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).Where(y => y <= currentYear).Distinct().ToList();
        var summary = string.Join("\n", sections["Professional summary"].Concat(sections["Skills"]));
        if (summary.Length > 2000) summary = summary[..2000];
        return profile with { Program = string.IsNullOrWhiteSpace(profile.Program) && programs.Count == 1 ? programs[0].Code : profile.Program, GraduationYear = profile.GraduationYear == 0 && years.Count == 1 ? years[0] : profile.GraduationYear, SkillsSummary = string.IsNullOrWhiteSpace(profile.SkillsSummary) && summary.Length > 0 ? summary : profile.SkillsSummary };
    }
}
