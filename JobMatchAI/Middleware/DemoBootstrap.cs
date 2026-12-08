using System.Security.Cryptography;
using System.Text.Json;
using JobMatchAI.Application.Authentication.Interfaces;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Domain.Enums;
using JobMatchAI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Middleware;

public static class DemoBootstrap
{
    public static async Task Run(AppDbContext db, IPasswordHasher hasher, string directory, string contentRoot, bool enabled)
    {
        if (!enabled || Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)) != "Data-Demo")
            throw new InvalidOperationException("Demo setup requires Demo:Enabled=true and a separate Data-Demo directory. Real records were not changed.");
        var marker = Path.Combine(directory, "demo-seeded-v1.json");
        if (File.Exists(marker))
        {
            Console.WriteLine("Demo data already exists. Records and passwords were preserved.");
            return;
        }
        if (await db.Users.AnyAsync())
            throw new InvalidOperationException("Unmarked database already contains accounts. Demo setup refuses to modify it.");
        var password = "Demo!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)) + "a9";
        var passwordHash = hasher.Hash(password);
        var now = DateTime.UtcNow;
        User Account(string first, string last, string alias, UserRole role) => new()
        { FirstName = first, LastName = last, Email = alias + "@demo.example", Role = role, PasswordHash = passwordHash, IsActive = true };
        var student = Account("Alex", "Santos", "student", UserRole.Student);
        var other = Account("Jamie", "Cruz", "student2", UserRole.Student);
        var alumni = Account("Mika", "Reyes", "alumni", UserRole.Alumni);
        var admin = Account("Demo", "Administrator", "admin", UserRole.Admin);
        var officer = Account("Demo", "Placement Officer", "placement", UserRole.PlacementOfficer);
        var owners = Enumerable.Range(1, 5).Select(i => Account("Demo", "Recruiter " + i, i == 1 ? "employer" : "employer" + i, UserRole.Employer)).ToArray();
        var accounts = new[] { student, other, alumni, admin, officer }.Concat(owners).ToArray();
        var resume = "DEMONSTRATION RESUME - FICTIONAL APPLICANT\nAlex Santos\nBS Information Technology\nSkills: C#, SQL, HTML, CSS, JavaScript, Communication.\nAcademic project: responsive career portal with application tracking.\nSeeking an internship or junior software role.";
        var s = new Student { UserId = student.Id, StudentIdNumber = "DEMO-STUDENT-01", Program = "BS Information Technology", YearLevel = YearLevel.Graduating, ResumeText = resume, ResumeFilePath = "demo-student-resume.docx" };
        var s2 = new Student { UserId = other.Id, StudentIdNumber = "DEMO-STUDENT-02", Program = "BS Business Administration", YearLevel = YearLevel.Graduating };
        var a = new Alumni { UserId = alumni.Id, Program = "BS Information Technology", GraduationDate = new DateOnly(now.Year - 1, 1, 1), CurrentEmployer = "Demo Harbor Digital", CurrentPosition = "Support Associate", SkillsSummary = "SQL, Customer Service, Communication", ResumeFilePath = "demo-alumni-resume.docx", ResumeText = "DEMONSTRATION RESUME - FICTIONAL APPLICANT\nMika Reyes\nBS Information Technology\nSQL, Customer Service, Communication\nSupport Associate at Demo Harbor Digital." };
        var companies = new[] { "Demo Northstar Technologies", "Demo Harbor Digital", "Demo Brightpath Services", "Demo Greenline Creative", "Demo Summit Operations" };
        var industries = new[] { "Information Technology", "Business Services", "Customer Support", "Design and Media", "Operations" };
        var employers = owners.Select((owner, i) => new Employer { UserId = owner.Id, CompanyName = companies[i], Industry = industries[i], Website = "https://example.com", CompanyDescription = "Fictional employer for the JobMatchAI presentation. No real hiring offer is represented." }).ToArray();
        var names = new[] { "C#", "SQL", "HTML", "CSS", "JavaScript", "PHP", "Laravel", "Customer Service", "Communication", "Teamwork", "Excel", "UI Design", "Problem Solving", "Technical Writing", "English", "Git", "Data Analysis", "Project Coordination", "Networking", "Quality Assurance" };
        var skills = names.Select((name, i) => new Skill { Name = name, Category = i is 8 or 9 or 12 or 17 ? Category.Soft : i == 14 ? Category.Language : i is 10 or 15 ? Category.Tool : Category.Technical, Description = "Sample skill catalog entry for demonstration and profile practice." }).ToArray();
        var titles = new[] { "Junior C# Developer", "Part Time Web Content Assistant", "Software Development Intern", "Contract QA Tester", "Freelance Interface Designer", "IT Support Associate", "Part Time Data Encoder", "Customer Service Intern", "Contract Reporting Analyst", "Freelance Web Developer", "Operations Assistant", "Part Time Service Associate", "IT Support Intern", "Contract Project Assistant", "Freelance Content Assistant" };
        var jobs = titles.Select((title, i) => new JobPosting
        {
            EmployerId = employers[i / 3].Id, Title = title, Description = "DEMO VACANCY. " + title + ". Work with a mentor, document tasks, and collaborate with the team. This listing is fictional and created for presentation only.",
            Requirements = i % 3 == 0 ? "C#, SQL, Communication" : i % 3 == 1 ? "HTML, CSS, JavaScript" : "Customer Service, Communication, Excel", PreferredSkills = "Teamwork, Problem Solving", MinExperienceYears = 0,
            MinSalary = i % 5 == 2 ? 5000 : 15000 + i * 500, MaxSalary = i % 5 == 2 ? 8000 : 22000 + i * 700,
            Location = i % 3 == 0 ? "Quezon City" : i % 3 == 1 ? "Hybrid - Metro Manila" : "Remote - Philippines", EmploymentType = (EmploymentType)(i % 5 + 1), Deadline = now.AddDays(120), IsActive = true
        }).ToArray();
        var selectedSkills = new[] { 0, 1, 2, 3, 4, 8 };
        var statuses = new[] { "Hired", "Interview", "Submitted", "Rejected" };
        var applications = statuses.Select((status, i) => new RecruitmentApplication { CandidateUserId = student.Id, CandidateName = student.FullName, JobId = jobs[i].Id, Status = status, CoverNote = "DEMO application: interested in developing my skills with your team.", ResumeText = resume, CreatedAt = now.AddDays(-8 + i), UpdatedAt = now.AddDays(-1) }).ToList();
        applications.Add(new RecruitmentApplication { CandidateUserId = alumni.Id, CandidateName = alumni.FullName, JobId = jobs[5].Id, Status = "Interview", CoverNote = "DEMO alumni career transition application.", ResumeText = a.ResumeText });
        applications.Add(new RecruitmentApplication { CandidateUserId = other.Id, CandidateName = other.FullName, JobId = jobs[10].Id, Status = "Submitted", CoverNote = "DEMO student application for operations." });
        var conversations = applications.Select(app => new Conversation { OwnerUserId = app.CandidateUserId, EmployerUserId = employers.Single(e => e.Id == jobs.Single(j => j.Id == app.JobId).EmployerId).UserId, ApplicationId = app.Id, Kind = "Recruitment", Subject = "DEMO · " + jobs.Single(j => j.Id == app.JobId).Title }).ToList();
        foreach (var owner in new[] { student, alumni, owners[0] })
            conversations.Add(new Conversation { OwnerUserId = owner.Id, Kind = "Support", Subject = "DEMO · Career and application assistance" });
        var messages = conversations.SelectMany(c => new[] {
            new InboxMessage { ConversationId = c.Id, SenderUserId = c.OwnerUserId, SenderName = accounts.Single(u => u.Id == c.OwnerUserId).FullName, Body = "DEMO MESSAGE: Hello, I would like to ask about my next application step.", CreatedAt = now.AddHours(-3) },
            new InboxMessage { ConversationId = c.Id, SenderUserId = c.Kind == "Support" ? officer.Id : c.EmployerUserId!.Value, SenderName = c.Kind == "Support" ? officer.FullName : accounts.Single(u => u.Id == c.EmployerUserId).FullName, Body = "DEMO MESSAGE: Thank you. Please review the application details and prepare your resume. We can discuss the next steps here.", CreatedAt = now.AddHours(-2) }
        }).ToArray();
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Users.AddRange(accounts); db.Students.AddRange(s, s2); db.Alumni.Add(a); db.Employers.AddRange(employers); db.Skills.AddRange(skills); db.JobPostings.AddRange(jobs);
        db.StudentSkills.AddRange(selectedSkills.Select(i => new StudentSkill { StudentId = s.Id, SkillId = skills[i].Id, ProficiencyLevel = 3, YearsOfExperience = 1 }));
        db.Certifications.AddRange(new Certification { StudentId = s.Id, Name = "DEMO Web Development Fundamentals", IssuingAuthority = "Fictional Training Center", DateIssued = now.AddMonths(-3), CredentialId = "DEMO-CERT-001" }, new Certification { StudentId = s.Id, Name = "DEMO SQL Foundations", IssuingAuthority = "Fictional Learning Academy", DateIssued = now.AddMonths(-2), CredentialId = "DEMO-CERT-002" });
        db.JobSkills.AddRange(jobs.SelectMany((job, i) => (i % 3 == 0 ? new[] { 0, 1, 8 } : i % 3 == 1 ? new[] { 2, 3, 4 } : new[] { 7, 8, 10 }).Select(k => new JobSkill { JobPostingId = job.Id, SkillId = skills[k].Id, IsRequired = true, MinimumProficiencyLevel = 2 })));
        db.JobApprovals.AddRange(jobs.Select((job, i) => new JobApproval { JobId = job.Id, Approved = i != 14, ReviewedBy = officer.Id, Note = i == 14 ? "DEMO pending review" : "DEMO approved vacancy" }));
        db.EmployerVerifications.AddRange(employers.Select((e, i) => new EmployerVerification { EmployerId = e.Id, Verified = i != 4, ReviewedBy = officer.Id }));
        db.RecruitmentApplications.AddRange(applications); db.Conversations.AddRange(conversations); db.InboxMessages.AddRange(messages);
        db.PlacementRecords.AddRange(new PlacementRecord { StudentId = s.Id, JobPostingId = jobs[0].Id, PlacementDate = now.AddDays(-1), PlacementStatus = PlacementStatus.Hired, Notes = "DEMO placement. Fictional successful hiring outcome." }, new PlacementRecord { StudentId = s.Id, JobPostingId = jobs[2].Id, PlacementDate = now.AddDays(-15), PlacementStatus = PlacementStatus.Internship, Notes = "DEMO internship record for presentation." });
        db.EmploymentHistories.Add(new EmploymentHistory { AlumniId = a.Id, CompanyName = companies[1], Position = "Support Associate", StartDate = DateOnly.FromDateTime(now.AddMonths(-6)), IsCurrent = true, Responsibilities = "DEMO employment history: handle support tickets and document resolutions." });
        foreach (var i in new[] { 4, 6, 7, 8, 9 })
        {
            var required = i % 3 == 0 ? new[] { 0, 1, 8 } : i % 3 == 1 ? new[] { 2, 3, 4 } : new[] { 7, 8, 10 };
            var overlap = required.Intersect(selectedSkills).Count();
            db.MatchResults.Add(new MatchResult { StudentId = s.Id, JobPostingId = jobs[i].Id, MatchScore = Math.Round(100d * overlap / required.Length, 1), MatchExplanation = $"DEMO · Skill overlap example: {overlap} of {required.Length} listed required skills match this sample profile. Deterministic catalog comparison; not a trained AI prediction or hiring decision." });
        }
        db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = admin.Id, Action = "Demo dataset created", Target = "Fictional records for five-role presentation only" });
        await db.SaveChangesAsync();
        var archive = Path.Combine(directory, "private-resumes"); Directory.CreateDirectory(archive);
        foreach (var candidate in new[] { student, alumni })
        {
            var template = Path.GetFullPath(Path.Combine(contentRoot, "../../tools/demo-resumes", candidate.Role == UserRole.Student ? "Student.docx" : "Alumni.docx"));
            var stored = candidate.Id.ToString("N") + ".docx";
            File.Copy(template, Path.Combine(archive, stored), true);
            await File.WriteAllTextAsync(Path.Combine(archive, candidate.Id.ToString("N") + ".json"), JsonSerializer.Serialize(new { StoredName = stored, DisplayName = "DEMO-" + candidate.FirstName + "-Resume.docx", ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document" }));
        }
        var credentials = "JOBMATCHAI DEMO ACCOUNTS - FICTIONAL DATA ONLY\n\n" + string.Join("\n", accounts.Select(u => u.Role + ": " + u.Email)) + "\n\nPassword for the above demo accounts: " + password + "\n\nUse only with the isolated Data-Demo database. Keep this file private.\n";
        var credentialsPath = Path.Combine(directory, "DEMO-ACCOUNTS.txt");
        await File.WriteAllTextAsync(credentialsPath, credentials);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(credentialsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await transaction.CommitAsync();
        await File.WriteAllTextAsync(marker, JsonSerializer.Serialize(new { Version = 1, CreatedAt = now, Fictional = true }));
        Console.WriteLine("Demo ready: 15 jobs, 5 employers, 20 skills, 10 accounts, resumes, applications, placements and inbox examples. Open Data-Demo/DEMO-ACCOUNTS.txt for local credentials.");
    }
}
