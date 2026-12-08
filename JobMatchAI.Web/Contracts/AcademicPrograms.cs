using System.Text.RegularExpressions;

namespace JobMatchAI.Domain
{
    /// <summary>
    /// Copy of Backend/JobMatchAI.Domain/AcademicPrograms.cs (the API uses it for matching). Keep both in sync.
    /// </summary>
    public static class AcademicPrograms
    {
        public static readonly IReadOnlyList<(string Code, string Name)> All =
        [
            ("BSIT", "BS Information Technology"),
            ("BSBA", "BS Business Administration"),
            ("BSHM", "BS Hospitality Management"),
            ("BSTM", "BS Tourism Management"),
            ("BSN", "BS Nursing"),
            ("BSPsych", "BS Psychology"),
            ("BSA", "BS Accountancy"), // legacy records
            ("BSMT", "BS Medical Technology"),
            ("BSPHARM", "BS Pharmacy"),
            ("BSPT", "BS Physical Therapy"),
            ("BSRT", "BS Radiologic Technology"),
            ("BSND", "BS Nutrition and Dietetics"),
            ("BPA", "Bachelor of Public Administration"),
            ("BSBIO", "BS Biology"),
            ("OTHER", "Other program / not listed")
        ];

        public static string Label(string code)
        {
            var match = All.FirstOrDefault(p => p.Code == code);
            return match.Code is null ? code : $"{match.Name} ({match.Code})";
        }

        public static string Canonical(string? program)
        {
            var key = Normalize(program);
            if (key is "bsnutritiondietetics" or "bsnutritionanddietetics") return "BSND";
            if (key == "bspublicadministration") return "BPA";
            if (key == "bsmedicaltechnology" || key == "bsmedtech") return "BSMT";
            foreach (var (code, name) in All)
                if (key == Normalize(code) || key == Normalize(name))
                    return code;
            return key;
        }

        /// <summary>The listed program code for this text, or null when it is not a listed program.</summary>
        public static string? KnownCode(string? program)
        {
            var canonical = Canonical(program);
            return All.Any(p => p.Code == canonical) ? canonical : null;
        }

        public static bool SameProgram(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right)
            && Canonical(left) == Canonical(right);

        private static string Normalize(string? text)
        {
            var value = (text ?? "").Trim().ToLowerInvariant();
            value = Regex.Replace(value, @"\bbachelor\s+of\s+science\b", "bs");
            value = Regex.Replace(value, @"\bb\.\s*s\.?", "bs");
            value = Regex.Replace(value, @"^bs\s+in\s+", "bs ");
            return Regex.Replace(value, @"[^a-z0-9]", "");
        }
    }
}
