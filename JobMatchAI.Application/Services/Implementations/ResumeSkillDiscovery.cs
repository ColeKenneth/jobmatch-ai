using System.Text.RegularExpressions;

namespace JobMatchAI.Application.Services.Implementations;

/// <summary>Conservative, discipline-neutral discovery from explicit skill lists.</summary>
public static class ResumeSkillDiscovery
{
    private static readonly Regex SkillHeading = new(@"^(skills|technical skills|professional skills|clinical skills|core skills|core competencies|competencies|skills\s*(?:and|&)\s*competencies|technical proficiency|areas of expertise|practical skills|transferable skills|soft skills)(?:\s*:\s*(.*)|\s*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex EndHeading = new(@"^(education|educational background|academic background|experience|work experience|professional experience|employment history|projects|certifications|certificates|licenses|training|awards|achievements|references|contact|personal information|objective|summary|professional summary|interests|hobbies|volunteer experience|internships?|clinical rotations|clinical experience|practicum|field experience|research experience|employment|work history|honors|honours|spoken languages|language proficiency)(?:\s*:.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Subheading = new(@"^(languages|programming languages|frameworks|databases|tools(?: and os)?|networking(?: and foundations)?|ai and data tools|software|clinical|clinical skills|laboratory|accounting|technical|soft skills|communication|hospitality|business|computer skills|equipment|systems)\s*:\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static bool Mentions(string text, string name) => !string.IsNullOrWhiteSpace(name) && Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(name.Trim())}(?![\p{{L}}\p{{N}}_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static bool SafeSkill(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 80 && name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 8 && Regex.IsMatch(name, @"^[\p{L}\p{N}][\p{L}\p{N} .+#/()&’'\-]*$") && !Regex.IsMatch(name, @"\b(?:email|phone|address|contact|reference|password|https?|www|redacted)\b|\d{5,}", RegexOptions.IgnoreCase);
    public static string[] Discover(string text, IEnumerable<string> catalog, IEnumerable<string>? aiSkills = null)
    {
        var names = new HashSet<string>(catalog.Where(n => !string.IsNullOrWhiteSpace(n) && Mentions(text,n)), StringComparer.OrdinalIgnoreCase);
        bool inside = false;
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r','\n').Split('\n'))
        {
            var line = raw.Trim().TrimStart('•','-','▪','–','*').Trim();
            if (line.Length == 0) continue;
            var heading = SkillHeading.Match(line);
            if (heading.Success) { inside = true; line = heading.Groups[2].Value; }
            else if (EndHeading.IsMatch(line)) { inside = false; continue; }
            if (!inside) continue;
            line = Subheading.Replace(line, "");
            // Stop at contact details even when a PDF puts several fields on one line.
            line = Regex.Split(line, @"\b(?:email|phone|address|contact)\s*:", RegexOptions.IgnoreCase)[0];
            foreach (var piece in Regex.Split(line, @"[,;|•▪\t]+"))
            {
                var name = piece.Trim().TrimEnd('.').Trim();
                if (SafeSkill(name)) names.Add(name);
            }
        }
        foreach (var name in aiSkills ?? [])
            if (SafeSkill(name) && Mentions(text, name)) names.Add(name.Trim());
        return names.Take(100).ToArray();
    }
    public static string? MissingProgram(string text)
    {
        var found = JobMatchAI.Domain.AcademicPrograms.All.Where(p => p.Code != "OTHER" && (Mentions(text,p.Code) || Mentions(text,p.Name) || Mentions(text,p.Name.Replace("BS ","Bachelor of Science in ")))).Select(p => p.Code).Distinct().ToArray();
        return found.Length == 1 ? found[0] : null;
    }
}
