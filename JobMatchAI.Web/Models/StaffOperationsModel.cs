namespace JobMatchAI.Web.Models;
public class StaffOperationsModel
{
    public string? Error { get; set; }
    public List<ProgramSummary> Programs { get; set; } = [];
    public List<MonthSummary> Months { get; set; } = [];
    public List<CredentialSummary> Credentials { get; set; } = [];
    public int PendingEmployers { get; set; }
    public int PendingJobs { get; set; }
    public int OpenSupport { get; set; }
    public int FeedReports { get; set; }
}
public record ProgramSummary(string Program, int Candidates, int Applications, int Hired);
public record MonthSummary(string Month, int Applications, int Hired);
public record CredentialSummary(string Name, string IssuingAuthority, DateTime DateIssued, DateTime? ExpiryDate);
