namespace JobMatchAI.Application.DTOs
{
    // Mirrors Backend/JobMatchAI.Application/Services/Implementations/AcademicRecordService.cs; keep in sync.
    public record RosterImportResult(int Added, int Updated, int Skipped, IReadOnlyList<string> Errors, int ProfilesSynced);

    public record RosterSummary(int Records, int Graduates, DateTime? LastUpload, int StudentsVerified, int StudentsNotVerified, int AlumniVerified, int AlumniNotVerified);

    public record AcademicStatusModel(string Status)
    {
        public bool Verified => Status == "Verified";
    }
}
