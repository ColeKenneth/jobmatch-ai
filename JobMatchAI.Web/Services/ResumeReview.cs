using System.Text.RegularExpressions;
namespace JobMatchAI.Web.Services;
public static class ResumeReview
{
    private static readonly Dictionary<string,string[]> Headings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Professional summary"] = ["summary", "professional summary", "profile", "objective", "career objective", "about me", "career summary", "professional objective"],
        ["Skills"] = ["skills", "technical skills", "core skills", "competencies", "core competencies", "technical competencies", "skills and competencies", "skills & competencies", "technical proficiency", "professional skills", "clinical skills", "areas of expertise", "practical skills", "transferable skills", "soft skills"],
        ["Certifications"] = ["certification", "certificate", "certifications", "certificates", "certifications & licenses", "certifications and licenses", "licenses", "licenses and certifications", "training and certifications", "seminars and training", "certifications and achievements", "certifications & achievements", "professional certifications", "licensure", "licenses and training", "training", "seminars", "workshops"],
        ["Experience"] = ["experience", "work experience", "employment history", "professional experience", "internship", "internships", "projects", "ojt", "clinical experience", "clinical rotations", "practicum", "volunteer experience", "professional training", "field experience", "research experience", "employment", "work history"],
        ["Education"] = ["education", "educational background", "academic background", "academic qualifications", "educational attainment", "qualifications", "academic history"],
        ["Achievements"] = ["awards", "achievements", "honors", "honours", "awards and achievements", "honors and awards"],
        ["Languages"] = ["language proficiency", "spoken languages", "languages spoken"]
    };
    public static Dictionary<string,List<string>> Extract(string? text)
    {
        var result = Headings.Keys.ToDictionary(k => k, _ => new List<string>());
        string? section = null;
        foreach(var raw in (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim(); if(line.Length == 0) continue;
            var separator = line.IndexOf(':');
            var head = Regex.Replace((separator >= 0 ? line[..separator] : line).Trim(), @"\s+", " ");
            var known = Headings.FirstOrDefault(pair => pair.Value.Contains(head, StringComparer.OrdinalIgnoreCase)).Key;
            if(known != null)
            {
                section = known;
                if(separator >= 0) Add(result[section], line[(separator + 1)..].Trim());
                continue;
            }
            if(Regex.IsMatch(head, @"^(references|contact|personal information|interests|hobbies)$", RegexOptions.IgnoreCase) || (head.Equals("languages", StringComparison.OrdinalIgnoreCase) && section != "Skills")) { section = null; continue; }
            if(section != null) Add(result[section], line);
        }
        return result;
    }
    public static List<string> CertificationCandidates(string? text)
    {
        return Extract(text)["Certifications"]
            .Select(line => line.Trim().TrimStart('•', '-', '*', '–', ' ').Trim())
            .Where(line => line.Length > 0 && !Regex.IsMatch(line,
                @"^(none|nil|n/?a|not applicable|no (certificates?|certifications?|licenses?|credentials?)( yet| available)?|not yet|[-–—]+)[.!]?$", RegexOptions.IgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static string? NameCandidate(string? text)
    {
        var lines = (text ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Take(6).ToList();
        foreach (var line in lines)
        {
            var match = Regex.Match(line, @"^(?:full name|name)\s*:\s*(.+)$", RegexOptions.IgnoreCase);
            if (match.Success && LooksLikeName(match.Groups[1].Value)) return match.Groups[1].Value.Trim();
        }
        return lines.Count > 0 && LooksLikeName(lines[0]) ? lines[0] : null;
    }
    private static bool LooksLikeName(string value)
    {
        value = value.Trim();
        if (value.Length > 100 || !Regex.IsMatch(value, @"^\p{L}[\p{L}.'’\-]*(?:\s+\p{L}[\p{L}.'’\-]*){1,5}$")) return false;
        return !Regex.IsMatch(value, @"\b(resume|curriculum|vitae|profile|student|engineer|developer|manager|nurse|assistant|university|college|objective|summary|professional|experience|skills|contact|education|certificate|certification)\b", RegexOptions.IgnoreCase);
    }
    public static bool NameDiffers(string? candidate, string? registered)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(registered)) return false;
        static string Normalize(string value) => Regex.Replace(value, @"[\s.]+", "").ToUpperInvariant();
        return Normalize(candidate) != Normalize(registered);
    }
    private static void Add(List<string> lines, string line)
    {
        if (line.Length > 0 && lines.Count < 25)
            lines.Add(line.Length > 500 ? line[..500] + "…" : line);
    }
}
