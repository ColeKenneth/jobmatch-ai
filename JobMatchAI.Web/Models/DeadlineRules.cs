namespace JobMatchAI.Web.Models;

public static class DeadlineRules
{
    public static DateTime? EndOfPhilippineDayUtc(DateTime? selectedDate) => selectedDate == null ? null
        : DateTime.SpecifyKind(selectedDate.Value.Date.AddDays(1).AddTicks(-1).AddHours(-8), DateTimeKind.Utc);

    public static DateTime PhilippineToday => DateTime.UtcNow.AddHours(8).Date;
}
