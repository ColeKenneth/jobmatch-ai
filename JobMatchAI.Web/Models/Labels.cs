using System.Globalization;
using JobMatchAI.Domain.Enums;

namespace JobMatchAI.Web.Models;

/// <summary>Human-readable labels for values shown to people. Dates are shown in Philippine time.</summary>
public static class Labels
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-PH");

    public static string Of(EmploymentType type) => type switch
    {
        EmploymentType.FullTime => "Full-time",
        EmploymentType.PartTime => "Part-time",
        EmploymentType.Internship => "Internship / OJT",
        _ => type.ToString()
    };

    private static DateTime Philippine(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(8);

    /// <summary>"Posted today", "Posted 3 days ago", or the date for older listings.</summary>
    public static string Posted(DateTime postedUtc)
    {
        var days = (DeadlineRules.PhilippineToday - Philippine(postedUtc).Date).Days;
        return days switch
        {
            <= 0 => "Posted today",
            1 => "Posted yesterday",
            < 30 => $"Posted {days} days ago",
            _ => "Posted " + Philippine(postedUtc).ToString("MMM d, yyyy", Culture)
        };
    }

    /// <summary>"Closes today", "Closes in 3 days", or "Closes Dec 5"; null when there is no deadline.</summary>
    public static string? Closes(DateTime? deadlineUtc)
    {
        if (deadlineUtc is not { } deadline)
            return null;
        var days = (Philippine(deadline).Date - DeadlineRules.PhilippineToday).Days;
        return days switch
        {
            <= 0 => "Closes today",
            1 => "Closes tomorrow",
            <= 7 => $"Closes in {days} days",
            _ => "Closes " + Philippine(deadline).ToString("MMM d", Culture)
        };
    }

    public static bool ClosingSoon(DateTime? deadlineUtc) =>
        deadlineUtc is { } deadline && (Philippine(deadline).Date - DeadlineRules.PhilippineToday).Days <= 7;

    /// <summary>"₱20,000–₱28,000 / month"; null when no salary is disclosed.</summary>
    public static string? Salary(decimal? min, decimal? max, string? period)
    {
        string Peso(decimal value) => "₱" + value.ToString("N0", Culture);
        var range = (min, max) switch
        {
            ({ } a, { } b) when a == b => Peso(a),
            ({ } a, { } b) => $"{Peso(a)}–{Peso(b)}",
            ({ } a, null) => "From " + Peso(a),
            (null, { } b) => "Up to " + Peso(b),
            _ => null
        };
        if (range == null)
            return null;
        var unit = period switch { "Monthly" => " / month", "Hourly" => " / hour", "Daily" => " / day", "Annual" => " / year", "Per project" => " / project", _ => "" };
        return range + unit;
    }

    /// <summary>Short "time ago" label for feed posts and comments: "Just now", "5m", "3h", "2d", or a date.</summary>
    public static string Ago(DateTime utc)
    {
        var age = DateTime.UtcNow - DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return age.TotalMinutes switch
        {
            < 1 => "Just now",
            < 60 => $"{(int)age.TotalMinutes}m",
            < 60 * 24 => $"{(int)age.TotalHours}h",
            < 60 * 24 * 7 => $"{(int)age.TotalDays}d",
            _ => Philippine(utc).ToString(Philippine(utc).Year == DeadlineRules.PhilippineToday.Year ? "MMM d" : "MMM d, yyyy", Culture)
        };
    }

    /// <summary>Full Philippine date and time, for tooltips and datetime attributes.</summary>
    public static string Exact(DateTime utc) => Philippine(utc).ToString("MMMM d, yyyy h:mm tt", Culture) + " PHT";

    /// <summary>Two-letter initials used as a company placeholder logo.</summary>
    public static string Initials(string? name)
    {
        var words = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).ToArray();
        return words.Length switch
        {
            0 => "?",
            1 => words[0][..Math.Min(2, words[0].Length)].ToUpperInvariant(),
            _ => $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}"
        };
    }
}
