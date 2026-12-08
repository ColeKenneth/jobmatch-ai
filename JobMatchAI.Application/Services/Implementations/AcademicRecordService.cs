using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using JobMatchAI.Domain;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Domain.Enums;
using JobMatchAI.Domain.Exceptions;
using JobMatchAI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace JobMatchAI.Application.Services.Implementations
{
    public record RosterImportResult(int Added, int Updated, int Skipped, IReadOnlyList<string> Errors, int ProfilesSynced);

    public record RosterSummary(int Records, int Graduates, DateTime? LastUpload, int StudentsVerified, int StudentsNotVerified, int AlumniVerified, int AlumniNotVerified);

    /// <summary>
    /// The registrar's roster. A student whose Student ID and name match a roster row gets program, year level,
    /// graduation date and GWA from the roster (they can't type their own); an ID that belongs to someone else is
    /// refused; an ID not in the roster is allowed but shown as "Not verified". Alumni match a graduate row by name.
    /// </summary>
    public class AcademicRecordService(AppDbContext db, ILogger<AcademicRecordService> logger)
    {
        public const string Verified = "Verified";
        public const string NotVerified = "Not verified";
        public const int MaxRows = 20000;

        private static readonly Regex StudentIdPattern = new(@"^\d{2}-[A-Z]{2}\d{5}$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Checks a student profile against the roster before it is saved. Returns the roster row to copy from,
        /// or null when the Student ID isn't in the roster. Throws when the ID belongs to a different person.
        /// </summary>
        public async Task<AcademicRecord?> RecordForStudentAsync(Guid userId, string studentIdNumber, CancellationToken ct = default)
        {
            var id = studentIdNumber.Trim().ToUpperInvariant();
            var record = await db.AcademicRecords.AsNoTracking().SingleOrDefaultAsync(r => r.StudentIdNumber == id, ct);
            if (record == null)
                return null;
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
            if (!SamePerson(record, user))
            {
                logger.LogWarning("Student ID {StudentId} entered by user {UserId} belongs to a different person in the registrar's records", id, userId);
                throw new BusinessRuleException("This Student ID belongs to a different student in the registrar's records. Check your Student ID, or message the Placement Office if your name is listed differently.");
            }
            if (record.Graduated)
                throw new BusinessRuleException("The registrar's records list this Student ID as graduated. Register as alumni instead, or message the Placement Office.");
            return record;
        }

        /// <summary>A unique graduate row for an alumni account, matched by name; null if none or ambiguous.</summary>
        public async Task<AcademicRecord?> RecordForAlumniAsync(Guid userId, CancellationToken ct = default)
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
            var candidates = (await db.AcademicRecords.AsNoTracking().Where(r => r.Graduated).ToListAsync(ct))
                .Where(r => SamePerson(r, user)).Take(2).ToList();
            return candidates.Count == 1 ? candidates[0] : null;
        }

        public static void Apply(AcademicRecord record, Student student)
        {
            student.Program = AcademicPrograms.Canonical(record.Program);
            student.YearLevel = record.YearLevel ?? YearLevel.Graduating;
            student.GraduationDate = record.GraduationDate;
            if (record.Gwa is { } gwa)
                student.Gwa = gwa;
        }

        public static void Apply(AcademicRecord record, Alumni alumni)
        {
            alumni.Program = AcademicPrograms.Canonical(record.Program);
            if (record.GraduationDate is { } date)
                alumni.GraduationDate = new DateOnly(date.Year, 1, 1);
        }

        public static bool Matches(AcademicRecord record, Student student) =>
            AcademicPrograms.SameProgram(record.Program, student.Program)
            && (record.YearLevel ?? YearLevel.Graduating) == student.YearLevel
            && record.GraduationDate == student.GraduationDate
            && (record.Gwa == null || record.Gwa == student.Gwa);

        public static bool Matches(AcademicRecord record, Alumni alumni) =>
            AcademicPrograms.SameProgram(record.Program, alumni.Program)
            && (record.GraduationDate == null || record.GraduationDate.Value.Year == alumni.GraduationDate.Year);

        /// <summary>"Verified" when the profile matches its roster row, otherwise "Not verified".</summary>
        public async Task<string> StatusAsync(Guid userId, CancellationToken ct = default)
        {
            var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, ct);
            if (student != null)
            {
                var record = await db.AcademicRecords.AsNoTracking().SingleOrDefaultAsync(r => r.StudentIdNumber == student.StudentIdNumber, ct);
                var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
                return record != null && !record.Graduated && SamePerson(record, user) && Matches(record, student) ? Verified : NotVerified;
            }
            var alumni = await db.Alumni.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct);
            if (alumni != null)
            {
                var record = await RecordForAlumniAsync(userId, ct);
                return record != null && Matches(record, alumni) ? Verified : NotVerified;
            }
            return NotVerified;
        }

        /// <summary>
        /// Verification status for many users at once (applicant lists, the staff summary), using a fixed number
        /// of queries however many users there are. Gives the same answer as <see cref="StatusAsync"/>.
        /// </summary>
        public async Task<Dictionary<Guid, string>> StatusesAsync(IEnumerable<Guid>? userIds, CancellationToken ct = default)
        {
            var ids = userIds?.Distinct().ToList();
            IQueryable<User> userQuery = db.Users.AsNoTracking();
            IQueryable<Student> studentQuery = db.Students.AsNoTracking();
            IQueryable<Alumni> alumniQuery = db.Alumni.AsNoTracking();
            if (ids != null)
            {
                userQuery = userQuery.Where(u => ids.Contains(u.Id));
                studentQuery = studentQuery.Where(s => ids.Contains(s.UserId));
                alumniQuery = alumniQuery.Where(a => ids.Contains(a.UserId));
            }
            var users = await userQuery.ToDictionaryAsync(u => u.Id, ct);
            var students = await studentQuery.ToListAsync(ct);
            var alumni = await alumniQuery.ToListAsync(ct);
            var studentNumbers = students.Select(s => s.StudentIdNumber).ToList();
            var byNumber = await db.AcademicRecords.AsNoTracking().Where(r => studentNumbers.Contains(r.StudentIdNumber)).ToDictionaryAsync(r => r.StudentIdNumber, ct);
            var graduates = alumni.Count == 0 ? [] : await db.AcademicRecords.AsNoTracking().Where(r => r.Graduated).ToListAsync(ct);

            var result = (ids ?? users.Keys.ToList()).ToDictionary(id => id, _ => NotVerified);
            foreach (var student in students)
                if (users.TryGetValue(student.UserId, out var user) && byNumber.TryGetValue(student.StudentIdNumber, out var record)
                    && !record.Graduated && SamePerson(record, user) && Matches(record, student))
                    result[student.UserId] = Verified;
            foreach (var alumnus in alumni)
            {
                if (!users.TryGetValue(alumnus.UserId, out var user) || students.Any(s => s.UserId == alumnus.UserId)) continue;
                var match = graduates.Where(r => SamePerson(r, user)).Take(2).ToList();
                if (match.Count == 1 && Matches(match[0], alumnus))
                    result[alumnus.UserId] = Verified;
            }
            return result;
        }

        public async Task<RosterSummary> SummaryAsync(CancellationToken ct = default)
        {
            var records = await db.AcademicRecords.CountAsync(ct);
            var graduates = await db.AcademicRecords.CountAsync(r => r.Graduated, ct);
            var last = await db.AcademicRecords.MaxAsync(r => (DateTime?)r.UploadedAt, ct);
            var statuses = await StatusesAsync(null, ct);
            var studentIds = await db.Students.Select(s => s.UserId).ToListAsync(ct);
            var alumniIds = await db.Alumni.Select(a => a.UserId).ToListAsync(ct);
            int Count(List<Guid> ids, bool verified) => ids.Count(id => (statuses.GetValueOrDefault(id) == Verified) == verified);
            return new RosterSummary(records, graduates, last, Count(studentIds, true), Count(studentIds, false), Count(alumniIds, true), Count(alumniIds, false));
        }

        /// <summary>
        /// Imports a registrar CSV. Rows are added or replaced by Student ID; invalid rows are skipped and reported.
        /// Profiles that match an imported row by Student ID and name are then updated to the registrar's values.
        /// </summary>
        public async Task<RosterImportResult> ImportCsvAsync(Stream csv, CancellationToken ct = default)
        {
            using var reader = new StreamReader(csv, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var header = ParseLine(await reader.ReadLineAsync(ct) ?? "");
            var columns = header.Select((name, index) => (Key: Regex.Replace(name.ToLowerInvariant(), "[^a-z]", ""), index))
                .GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().index);
            int Col(params string[] names) => names.Select(n => columns.TryGetValue(n, out var i) ? i : -1).FirstOrDefault(i => i >= 0, -1);
            var cId = Col("studentid", "studentidnumber", "studentno", "idnumber");
            var cFirst = Col("firstname", "givenname");
            var cLast = Col("lastname", "surname", "familyname");
            var cProgram = Col("program", "degreeprogram", "course");
            var cYear = Col("yearlevel", "year");
            var cGrad = Col("graduationdate", "expectedgraduation", "expectedgraduationdate", "dategraduated");
            var cGwa = Col("gwa", "generalweightedaverage");
            var cStatus = Col("status", "enrollmentstatus");
            if (cId < 0 || cFirst < 0 || cLast < 0 || cProgram < 0)
                throw new BusinessRuleException("The file needs these columns: Student ID, First name, Last name, Program. Optional: Year level, Graduation date, GWA, Status.");

            var errors = new List<string>();
            var rows = new Dictionary<string, AcademicRecord>(StringComparer.Ordinal);
            int line = 1, skipped = 0;
            string? text;
            while ((text = await reader.ReadLineAsync(ct)) != null)
            {
                line++;
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (rows.Count >= MaxRows) { errors.Add($"Stopped at line {line}: a file can have up to {MaxRows} rows."); break; }
                var f = ParseLine(text);
                string Cell(int i) => i >= 0 && i < f.Count ? f[i].Trim() : "";
                var problem = Validate(Cell(cId), Cell(cFirst), Cell(cLast), Cell(cProgram), Cell(cYear), Cell(cGrad), Cell(cGwa), Cell(cStatus), out var record);
                if (problem != null || record == null)
                {
                    skipped++;
                    if (errors.Count < 25) errors.Add($"Line {line}: {problem}");
                    continue;
                }
                if (rows.ContainsKey(record.StudentIdNumber))
                {
                    skipped++;
                    if (errors.Count < 25) errors.Add($"Line {line}: Student ID {record.StudentIdNumber} appears more than once; the first row was kept.");
                    continue;
                }
                rows[record.StudentIdNumber] = record;
            }

            var ids = rows.Keys.ToList();
            var existing = await db.AcademicRecords.Where(r => ids.Contains(r.StudentIdNumber)).ToDictionaryAsync(r => r.StudentIdNumber, ct);
            int added = 0, updated = 0;
            var now = DateTime.UtcNow;
            foreach (var row in rows.Values)
            {
                if (existing.TryGetValue(row.StudentIdNumber, out var current))
                {
                    current.FirstName = row.FirstName; current.LastName = row.LastName; current.Program = row.Program;
                    current.YearLevel = row.YearLevel; current.GraduationDate = row.GraduationDate; current.Gwa = row.Gwa;
                    current.Graduated = row.Graduated; current.UploadedAt = now;
                    updated++;
                }
                else
                {
                    row.UploadedAt = now;
                    db.AcademicRecords.Add(row);
                    added++;
                }
            }
            await db.SaveChangesAsync(ct);
            var synced = await SyncProfilesAsync(ids, ct);
            logger.LogInformation("Registrar roster import: {Added} added, {Updated} updated, {Skipped} skipped, {Synced} profiles synced", added, updated, skipped, synced);
            return new RosterImportResult(added, updated, skipped, errors, synced);
        }

        /// <summary>Copies registrar values onto matching student and alumni profiles.</summary>
        private async Task<int> SyncProfilesAsync(IReadOnlyCollection<string> studentIds, CancellationToken ct)
        {
            var records = await db.AcademicRecords.AsNoTracking().Where(r => studentIds.Contains(r.StudentIdNumber)).ToListAsync(ct);
            var byId = records.ToDictionary(r => r.StudentIdNumber);
            var synced = 0;
            var students = await db.Students.Include(s => s.User).Where(s => studentIds.Contains(s.StudentIdNumber)).ToListAsync(ct);
            foreach (var student in students)
                if (byId.TryGetValue(student.StudentIdNumber, out var record) && !record.Graduated && student.User != null && SamePerson(record, student.User) && !Matches(record, student))
                {
                    Apply(record, student);
                    synced++;
                }
            if (records.Any(r => r.Graduated))
            {
                var allGraduates = await db.AcademicRecords.AsNoTracking().Where(r => r.Graduated).ToListAsync(ct);
                foreach (var alumni in await db.Alumni.Include(a => a.User).ToListAsync(ct))
                {
                    if (alumni.User == null) continue;
                    var match = allGraduates.Where(r => SamePerson(r, alumni.User)).Take(2).ToList();
                    if (match.Count == 1 && studentIds.Contains(match[0].StudentIdNumber) && !Matches(match[0], alumni))
                    {
                        Apply(match[0], alumni);
                        synced++;
                    }
                }
            }
            await db.SaveChangesAsync(ct);
            return synced;
        }

        private static string? Validate(string id, string first, string last, string program, string year, string grad, string gwa, string status, out AcademicRecord? record)
        {
            record = null;
            id = id.ToUpperInvariant();
            if (!StudentIdPattern.IsMatch(id)) return $"Student ID \"{id}\" must look like 22-QC12345.";
            if (first.Length is 0 or > 100 || last.Length is 0 or > 100) return "First and last name are required (up to 100 characters).";
            var code = AcademicPrograms.Canonical(program);
            if (!AcademicPrograms.All.Any(p => p.Code == code)) return $"Unknown program \"{program}\". Use one of: {string.Join(", ", AcademicPrograms.All.Select(p => p.Code))}.";
            var graduated = Regex.IsMatch(status, "^(graduated|graduate|alumni|alumnus|alumna)$", RegexOptions.IgnoreCase)
                || Regex.IsMatch(year, "^(alumni|graduated)$", RegexOptions.IgnoreCase);
            YearLevel? level = null;
            if (!graduated)
            {
                if (year.Length == 0 || Regex.IsMatch(year, "^(graduating|4|4th|4th year|fourth year|5|5th|5th year)$", RegexOptions.IgnoreCase))
                    level = YearLevel.Graduating;
                else
                    return $"Year level \"{year}\" isn't supported. JobMatchAI is for graduating students (Graduating) and graduates (Alumni).";
            }
            DateOnly? date = null;
            if (grad.Length > 0)
            {
                string[] formats = ["yyyy-MM-dd", "M/d/yyyy", "MM/dd/yyyy", "yyyy-MM", "yyyy"];
                if (!DateOnly.TryParseExact(grad, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    return $"Graduation date \"{grad}\" must look like 2026-06-15.";
                date = parsed;
            }
            else if (graduated)
                return "Graduation date is required for graduates.";
            decimal? gwaValue = null;
            if (gwa.Length > 0)
            {
                if (!decimal.TryParse(gwa, NumberStyles.Number, CultureInfo.InvariantCulture, out var g) || g < 1m || g > 5m)
                    return $"GWA \"{gwa}\" must be between 1.00 and 5.00.";
                gwaValue = Math.Round(g, 2);
            }
            record = new AcademicRecord
            {
                StudentIdNumber = id, FirstName = first, LastName = last, Program = code,
                YearLevel = level, GraduationDate = date, Gwa = gwaValue, Graduated = graduated
            };
            return null;
        }

        /// <summary>Same last name, and the first given name matches (middle names and accents ignored).</summary>
        public static bool SamePerson(AcademicRecord record, User user) =>
            Key(record.LastName) == Key(user.LastName)
            && FirstToken(record.FirstName) is { Length: > 0 } first
            && first == FirstToken(user.FirstName);

        private static string FirstToken(string? name) =>
            (Fold(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "");

        private static string Key(string? name) => Fold(name).Replace(" ", "");

        private static string Fold(string? name)
        {
            var decomposed = (name ?? "").Normalize(NormalizationForm.FormD);
            var letters = new StringBuilder();
            foreach (var c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                letters.Append(char.IsLetter(c) ? char.ToLowerInvariant(c) : ' ');
            }
            return Regex.Replace(letters.ToString(), @"\s+", " ").Trim();
        }

        /// <summary>Splits one CSV line, honouring double-quoted fields.</summary>
        private static List<string> ParseLine(string line)
        {
            var fields = new List<string>();
            var current = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else current.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { fields.Add(current.ToString()); current.Clear(); }
                else current.Append(c);
            }
            fields.Add(current.ToString());
            return fields;
        }
    }
}
