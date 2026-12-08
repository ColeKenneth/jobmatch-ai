using System.Security.Cryptography;
using JobMatchAI.Application.Authentication.Interfaces;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Domain.Enums;
using JobMatchAI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Middleware;

public record SampleDataStatus(bool Present, int Accounts, int Companies, int Vacancies, int Posts, int Applications);

/// <summary>
/// Realistic sample records in the live database so every page has something to show: fictional companies,
/// vacancies with matching criteria, students, alumni, applications, inbox threads, placements and feed posts.
/// Every sample account uses the <see cref="Domain"/> email domain, and every other sample record hangs off one
/// of those accounts, so <see cref="RemoveAsync"/> removes exactly the sample data and never a real account.
/// Sample students and alumni are also added to the registrar roster with IDs in the reserved "SD" range.
/// </summary>
public class SampleData(AppDbContext db, IPasswordHasher hasher, IConfiguration config, IWebHostEnvironment env, ILogger<SampleData> logger)
{
    public const string Domain = "sample.wcc-jobmatch.test";
    public const string RosterPrefix = "SD";
    private const string CredentialsFile = "SAMPLE-ACCOUNTS.txt";

    private string DataDirectory => Path.GetFullPath(config["Data:Directory"] ?? Path.Combine(env.ContentRootPath, "../../Data"));
    private IQueryable<User> SampleUsers => db.Users.Where(u => u.Email.EndsWith("@" + Domain));

    public async Task<SampleDataStatus> StatusAsync(CancellationToken ct = default)
    {
        var users = SampleUsers.Select(u => u.Id);
        var employers = db.Employers.Where(e => users.Contains(e.UserId)).Select(e => e.Id);
        return new SampleDataStatus(
            await users.AnyAsync(ct),
            await users.CountAsync(ct),
            await employers.CountAsync(ct),
            await db.JobPostings.CountAsync(j => employers.Contains(j.EmployerId), ct),
            await db.FeedPosts.CountAsync(p => users.Contains(p.AuthorUserId), ct),
            await db.RecruitmentApplications.CountAsync(a => users.Contains(a.CandidateUserId), ct));
    }

    /// <summary>Removes every sample account and everything attached to it. Real accounts are never touched.</summary>
    public async Task<int> RemoveAsync(Guid actorUserId, CancellationToken ct = default)
    {
        var userIds = await SampleUsers.Select(u => u.Id).ToListAsync(ct);
        if (userIds.Count == 0)
            return 0;
        var employerIds = await db.Employers.Where(e => userIds.Contains(e.UserId)).Select(e => e.Id).ToListAsync(ct);
        var jobIds = await db.JobPostings.Where(j => employerIds.Contains(j.EmployerId)).Select(j => j.Id).ToListAsync(ct);
        var applicationIds = await db.RecruitmentApplications
            .Where(a => userIds.Contains(a.CandidateUserId) || jobIds.Contains(a.JobId)).Select(a => a.Id).ToListAsync(ct);
        var conversationIds = await db.Conversations
            .Where(c => userIds.Contains(c.OwnerUserId) || (c.EmployerUserId != null && userIds.Contains(c.EmployerUserId.Value))
                || (c.ApplicationId != null && applicationIds.Contains(c.ApplicationId.Value)))
            .Select(c => c.Id).ToListAsync(ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Applications, conversations and messages use Restrict foreign keys, so they go first, explicitly.
        await db.InboxMessages.Where(m => conversationIds.Contains(m.ConversationId) || userIds.Contains(m.SenderUserId)).ExecuteDeleteAsync(ct);
        await db.Conversations.Where(c => conversationIds.Contains(c.Id)).ExecuteDeleteAsync(ct);
        await db.RecruitmentApplications.Where(a => applicationIds.Contains(a.Id)).ExecuteDeleteAsync(ct);
        await db.FeedPosts.Where(p => userIds.Contains(p.AuthorUserId) || (p.EmployerId != null && employerIds.Contains(p.EmployerId.Value))).ExecuteDeleteAsync(ct);
        // Only roster rows in the reserved range that also carry a sample person's name; real rows are never touched.
        var sampleNames = (await db.Users.Where(u => userIds.Contains(u.Id)).Select(u => new { u.FirstName, u.LastName }).ToListAsync(ct))
            .Select(n => (n.FirstName, n.LastName)).ToHashSet();
        var rosterIds = (await db.AcademicRecords.Where(r => r.StudentIdNumber.Substring(3, 2) == RosterPrefix).ToListAsync(ct))
            .Where(r => sampleNames.Contains((r.FirstName, r.LastName))).Select(r => r.Id).ToList();
        await db.AcademicRecords.Where(r => rosterIds.Contains(r.Id)).ExecuteDeleteAsync(ct);
        await db.JobPostings.Where(j => jobIds.Contains(j.Id)).ExecuteDeleteAsync(ct);
        var removed = await db.Users.Where(u => userIds.Contains(u.Id)).ExecuteDeleteAsync(ct);
        db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = actorUserId, Action = "Sample data removed", Target = $"{removed} sample accounts" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        File.Delete(Path.Combine(DataDirectory, CredentialsFile));
        logger.LogInformation("Removed sample data: {Accounts} accounts, {Jobs} vacancies, {Applications} applications", removed, jobIds.Count, applicationIds.Count);
        return removed;
    }

    /// <summary>Adds the sample records. Refuses if they are already there.</summary>
    public async Task<SampleDataStatus> AddAsync(Guid actorUserId, CancellationToken ct = default)
    {
        if (await SampleUsers.AnyAsync(ct))
            throw new InvalidOperationException("Sample data is already in the database. Remove it first to add a fresh copy.");

        var now = DateTime.UtcNow;
        var password = "Sample-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)) + "-wcc";
        var hash = hasher.Hash(password);
        User Person(string first, string last, string alias, UserRole role, bool active = true) => new()
        {
            FirstName = first, LastName = last, Email = alias + "@" + Domain, Role = role, PasswordHash = active ? hash : hasher.Hash(Convert.ToHexString(RandomNumberGenerator.GetBytes(24))),
            IsActive = active, CreatedAt = now.AddDays(-Random.Shared.Next(20, 90))
        };

        // ---------- Skills (catalog entries are shared; only missing names are added and they stay on removal) ----------
        var catalog = await db.Skills.ToListAsync(ct);
        Skill SkillNamed(string name, Category category)
        {
            var found = catalog.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
            var added = new Skill { Name = name, Category = category, Description = "Added with the sample data." };
            catalog.Add(added);
            db.Skills.Add(added);
            return added;
        }
        var csharp = SkillNamed("C#", Category.Technical); var sql = SkillNamed("SQL", Category.Technical);
        var js = SkillNamed("JavaScript", Category.Technical); var html = SkillNamed("HTML", Category.Technical);
        var css = SkillNamed("CSS", Category.Technical); var git = SkillNamed("Git", Category.Tool);
        var support = SkillNamed("Technical Support", Category.Technical); var networking = SkillNamed("Networking", Category.Technical);
        var excel = SkillNamed("Microsoft Excel", Category.Tool); var communication = SkillNamed("Communication", Category.Soft);
        var customer = SkillNamed("Customer Service", Category.Soft); var teamwork = SkillNamed("Teamwork", Category.Soft);
        var english = SkillNamed("English", Category.Language); var dataAnalysis = SkillNamed("Data Analysis", Category.Technical);
        var frontOffice = SkillNamed("Front Office Operations", Category.Technical); var fnb = SkillNamed("Food and Beverage Service", Category.Technical);
        var housekeeping = SkillNamed("Housekeeping", Category.Technical); var tours = SkillNamed("Tour Packaging", Category.Technical);
        var reservations = SkillNamed("Ticketing and Reservations", Category.Technical); var patientCare = SkillNamed("Patient Care", Category.Technical);
        var vitals = SkillNamed("Vital Signs Monitoring", Category.Technical); var bookkeeping = SkillNamed("Bookkeeping", Category.Technical);
        var reporting = SkillNamed("Financial Reporting", Category.Technical); var recruitment = SkillNamed("Recruitment", Category.Technical);
        var assessment = SkillNamed("Psychological Assessment", Category.Technical); var problem = SkillNamed("Problem Solving", Category.Soft);
        var sales = SkillNamed("Sales", Category.Soft); var marketing = SkillNamed("Digital Marketing", Category.Technical);

        // ---------- Accounts ----------
        var office = Person("Placement", "Office", "placement-office", UserRole.PlacementOfficer, active: false);
        var recruiters = new[]
        {
            Person("Paolo", "Villareal", "talent.lakandula", UserRole.Employer),
            Person("Kristine", "Mendoza", "hr.tanglaw", UserRole.Employer),
            Person("Ramon", "Dizon", "people.sampaguita", UserRole.Employer),
            Person("Liza", "Fernandez", "careers.lakbayisla", UserRole.Employer),
            Person("Teresa", "Galang", "nursing.mabiniridge", UserRole.Employer),
            Person("Jerome", "Dalisay", "recruit.dalisayco", UserRole.Employer),
            Person("Hannah", "Ocampo", "hello.sinagpeople", UserRole.Employer)
        };
        var studentUsers = new[]
        {
            Person("Andrea", "Lim", "andrea.lim", UserRole.Student),
            Person("Carlo", "Bautista", "carlo.bautista", UserRole.Student),
            Person("Bea", "Navarro", "bea.navarro", UserRole.Student),
            Person("Joshua", "Ramos", "joshua.ramos", UserRole.Student),
            Person("Patricia", "Gomez", "patricia.gomez", UserRole.Student),
            Person("Miguel", "Torres", "miguel.torres", UserRole.Student),
            Person("Nicole", "Aquino", "nicole.aquino", UserRole.Student)
        };
        var alumniUsers = new[]
        {
            Person("Rafael", "Cruz", "rafael.cruz", UserRole.Alumni),
            Person("Danica", "Soriano", "danica.soriano", UserRole.Alumni),
            Person("Kevin", "Manalo", "kevin.manalo", UserRole.Alumni)
        };

        // ---------- Companies ----------
        Employer Company(User owner, string name, string industry, string description) => new()
        { UserId = owner.Id, CompanyName = "[DEMO] " + name, Industry = industry, CompanyDescription = "Fictional company for defense simulation only; not a verified real business. " + description };
        var lakandula = Company(recruiters[0], "Lakandula Software Labs", "Information Technology",
            "A Quezon City software studio building web and mobile systems for schools, clinics and local government units. Around 80 engineers, with a structured trainee program for fresh graduates.");
        var tanglaw = Company(recruiters[1], "Tanglaw Contact Solutions", "Business Process Outsourcing",
            "Customer care and technical support for telecom and e-commerce clients, operating 24/7 from Ortigas Center. Paid training, HMO from day one and night differential.");
        var sampaguita = Company(recruiters[2], "The Sampaguita Grove Hotel", "Hospitality",
            "A 160-room business hotel along Aurora Boulevard with two restaurants, an events hall and a rooftop pool. Known for hiring and growing hospitality graduates.");
        var lakbay = Company(recruiters[3], "Lakbay Isla Travel Co.", "Travel and Tourism",
            "A DOT-accredited travel agency in Makati arranging domestic island packages, corporate retreats and outbound group tours.");
        var mabini = Company(recruiters[4], "Mabini Ridge Medical Center", "Healthcare",
            "A 200-bed tertiary hospital in Quezon City with emergency, surgical and outpatient services and a nurse residency program.");
        var dalisay = Company(recruiters[5], "Dalisay & Co. Accounting Services", "Accounting and Finance",
            "Bookkeeping, tax compliance and audit support for small and medium enterprises across Metro Manila.");
        var sinag = Company(recruiters[6], "Sinag People Partners", "Human Resources",
            "An HR consultancy offering recruitment, assessment and employee wellness programs to growing companies.");
        var companies = new[] { lakandula, tanglaw, sampaguita, lakbay, mabini, dalisay, sinag };

        // ---------- Vacancies ----------
        var jobs = new List<(JobPosting Job, Skill[] Skills)>();
        void Vacancy(Employer employer, string title, string location, EmploymentType type, decimal? min, decimal? max, string period, int postedDaysAgo, int closesInDays,
            string programs, string? certificates, int years, string description, string qualifications, string? benefits, params Skill[] skills)
        {
            var requirements = $"Program: {programs}\n" + (certificates == null ? "" : $"Certifications: {certificates}\n") + qualifications;
            jobs.Add((new JobPosting
            {
                EmployerId = employer.Id, Title = title, Location = location, EmploymentType = type, MinSalary = min, MaxSalary = max, SalaryPeriod = period,
                PostedDate = now.AddDays(-postedDaysAgo).AddHours(-Random.Shared.Next(1, 9)), Deadline = now.AddDays(closesInDays), IsActive = true,
                MinExperienceYears = years, Description = "DEMO VACANCY — fictional listing, not a real job offer. " + description, Requirements = requirements, Benefits = benefits,
                PreferredSkills = string.Join(", ", skills.Skip(3).Select(s => s.Name))
            }, skills));
        }
        Vacancy(lakandula, "Junior .NET Developer", "Quezon City (Eastwood) · Hybrid", EmploymentType.FullTime, 25000, 32000, "Monthly", 2, 40,
            "BSIT", null, 0,
            "Join our product team building a school records platform used by 40 campuses. You will write C# and SQL, fix bugs reported by users and pair with a senior developer every week.",
            "Fresh graduates are welcome. A capstone or portfolio project you can walk us through.", "HMO with one dependent, 13th month pay, hybrid setup (3 days on site), laptop provided",
            csharp, sql, git, js, problem);
        Vacancy(lakandula, "Software Development Intern", "Quezon City (Eastwood)", EmploymentType.Internship, 6000, 8000, "Monthly", 5, 25,
            "BSIT", null, 0,
            "A 486-hour OJT placement on our web team. Interns build small features in HTML, CSS and JavaScript, write test cases and join daily stand-ups.",
            "Endorsement letter from your school. Available Monday to Friday.", "Allowance, certificate of completion, chance of absorption",
            html, css, js, git, teamwork);
        Vacancy(lakandula, "IT Support Specialist", "Quezon City", EmploymentType.FullTime, 20000, 24000, "Monthly", 9, 30,
            "BSIT", "TESDA NC II Computer Systems Servicing", 1,
            "Keep 120 staff productive: set up laptops, troubleshoot network issues, manage accounts and document fixes in our ticketing system.",
            "At least 1 year of help desk or OJT support experience.", "HMO, 13th month pay, rice allowance",
            support, networking, communication, problem);
        Vacancy(tanglaw, "Technical Support Representative", "Pasig (Ortigas Center) · Onsite", EmploymentType.FullTime, 22000, 26000, "Monthly", 1, 45,
            "BSIT; BSBA", null, 0,
            "Help customers fix internet and device issues over voice and chat. Two weeks of paid product training before you take live calls.",
            "Clear spoken and written English. Willing to work night shifts.", "HMO on day one, night differential, monthly performance bonus",
            support, english, customer, communication);
        Vacancy(tanglaw, "Customer Service Associate (Non-voice)", "Pasig (Ortigas Center)", EmploymentType.FullTime, 18000, 21000, "Monthly", 12, 20,
            "BSBA; BSHM; BSTM", null, 0,
            "Answer customer emails and chats for an online retail client. Shifting schedule with weekends off.",
            "Typing speed of at least 35 words per minute.", "HMO, paid training, transportation allowance",
            customer, english, communication);
        Vacancy(sampaguita, "Front Desk Agent", "Quezon City (Aurora Blvd.)", EmploymentType.FullTime, 18000, 20000, "Monthly", 3, 35,
            "BSHM; BSTM", null, 0,
            "Welcome guests, handle check-in and check-out, and coordinate with housekeeping and concierge in a busy business hotel.",
            "Pleasing personality and confident English. Willing to work rotating shifts.", "Duty meals, service charge, HMO after regularization, uniform",
            frontOffice, customer, english, communication);
        Vacancy(sampaguita, "Food and Beverage Service Trainee", "Quezon City (Aurora Blvd.)", EmploymentType.Internship, null, null, "Monthly", 6, 28,
            "BSHM", "TESDA NC II Food and Beverage Services", 0,
            "Rotate through our all-day restaurant, banquet and room service teams during your OJT.",
            "Endorsement from your school and a valid health certificate.", "Duty meals and certificate of completion",
            fnb, customer, teamwork);
        Vacancy(sampaguita, "Housekeeping Supervisor", "Quezon City", EmploymentType.FullTime, 24000, 28000, "Monthly", 15, 21,
            "BSHM", null, 2,
            "Lead a team of 12 room attendants, inspect rooms and manage linen and amenity inventory.",
            "At least 2 years in hotel housekeeping.", "Service charge, HMO, duty meals",
            housekeeping, teamwork, communication);
        Vacancy(lakbay, "Travel Consultant", "Makati (Legazpi Village) · Hybrid", EmploymentType.FullTime, 20000, 25000, "Monthly", 4, 30,
            "BSTM", null, 0,
            "Design domestic and Asia tour packages, book flights and hotels, and look after clients from inquiry to return.",
            "Knowledge of a GDS such as Amadeus is a plus.", "Sales incentives, familiarization trips, HMO",
            tours, reservations, customer, sales);
        Vacancy(lakbay, "Tourism Marketing Intern", "Makati · Remote-friendly", EmploymentType.Internship, 5000, 5000, "Monthly", 8, 24,
            "BSTM; BSBA", null, 0,
            "Write social media posts and destination guides, and help run our travel fair booth.",
            "A sample of your writing or social media work.", "Allowance and flexible schedule",
            marketing, communication, english);
        Vacancy(mabini, "Staff Nurse (Medical-Surgical Ward)", "Quezon City", EmploymentType.FullTime, 35000, 40000, "Monthly", 2, 45,
            "BSN", "Philippine Nursing License; Basic Life Support (BLS)", 0,
            "Provide direct patient care on a 30-bed medical-surgical ward under our nurse residency program.",
            "Active PRC license. New passers are welcome.", "HMO with two dependents, free uniforms, paid continuing education",
            patientCare, vitals, communication, teamwork);
        Vacancy(dalisay, "Junior Accountant", "Mandaluyong · Hybrid", EmploymentType.FullTime, 23000, 27000, "Monthly", 7, 30,
            "BSA", null, 0,
            "Prepare books of accounts, bank reconciliations and BIR filings for a portfolio of SME clients.",
            "Board passers or reviewees are welcome.", "Review leave for the CPA board exam, HMO, 13th month pay",
            bookkeeping, excel, reporting, dataAnalysis);
        Vacancy(dalisay, "Bookkeeping Assistant (Part-time)", "Remote · Philippines", EmploymentType.PartTime, 250, 300, "Hourly", 18, 14,
            "BSA; BSBA", null, 0,
            "Encode receipts, update ledgers and prepare monthly summaries for three small clients. 20 hours a week.",
            "Comfortable with spreadsheets.", null,
            bookkeeping, excel);
        Vacancy(sinag, "Recruitment Associate", "Mandaluyong (Shaw Blvd.)", EmploymentType.FullTime, 21000, 25000, "Monthly", 3, 35,
            "BSPsych; BSBA", null, 0,
            "Source candidates, run initial interviews and coordinate assessments for clients in BPO, retail and healthcare.",
            "Interest in people work. Fresh graduates welcome.", "HMO, performance incentives, hybrid after 3 months",
            recruitment, communication, assessment, english);
        Vacancy(sinag, "Psychometrician Trainee", "Mandaluyong", EmploymentType.Contract, 20000, 22000, "Monthly", 10, 30,
            "BSPsych", "Registered Psychometrician (RPm)", 0,
            "Administer and score pre-employment tests, and help write assessment reports under a licensed psychologist.",
            "RPm license or taking the next board exam.", "Six-month contract with option to extend",
            assessment, communication, dataAnalysis);

        // Expanded defense scenarios: every supported program has all three employment options.
        var lab = SkillNamed("Laboratory Safety", Category.Technical);
        var inventory = SkillNamed("Inventory Management", Category.Technical);
        var rehab = SkillNamed("Rehabilitation Support", Category.Technical);
        var imaging = SkillNamed("Medical Imaging", Category.Technical);
        var nutrition = SkillNamed("Nutrition Assessment", Category.Technical);
        Vacancy(lakandula, "Web Application Developer", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSIT", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", support, excel, communication);
        Vacancy(lakandula, "IT Help Desk Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSIT", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(lakandula, "Software QA Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSIT", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(tanglaw, "Business Operations Associate", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSBA", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", marketing, excel, communication);
        Vacancy(tanglaw, "Sales Support Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSBA", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(tanglaw, "Marketing Operations Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSBA", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(sampaguita, "Guest Services Associate", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSHM", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", frontOffice, excel, communication);
        Vacancy(sampaguita, "Banquet Service Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSHM", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(sampaguita, "Hotel Operations Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSHM", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(lakbay, "Reservations Coordinator", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSTM", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", reservations, excel, communication);
        Vacancy(lakbay, "Travel Desk Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSTM", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(lakbay, "Tour Planning Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSTM", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(mabini, "Registered Nurse", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSN", "Applicable active PRC professional license", 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Active appropriate professional license required.", "Illustrative compensation only", patientCare, excel, communication);
        Vacancy(mabini, "Healthcare Records Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSN", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(mabini, "Supervised Nursing Practicum", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSN", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(sinag, "HR Operations Associate", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSPsych", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", recruitment, excel, communication);
        Vacancy(sinag, "Recruitment Support Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSPsych", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(sinag, "HR Practicum Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSPsych", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(dalisay, "Accounting Associate", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSA", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", bookkeeping, excel, communication);
        Vacancy(dalisay, "Accounts Clerk", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSA", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(dalisay, "Audit Support Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSA", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(mabini, "Licensed Medical Technologist", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSMT", "Applicable active PRC professional license", 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Active appropriate professional license required.", "Illustrative compensation only", lab, excel, communication);
        Vacancy(mabini, "Laboratory Records Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSMT", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(mabini, "Supervised Laboratory Practicum", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSMT", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(mabini, "Licensed Pharmacist", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSPHARM", "Applicable active PRC professional license", 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Active appropriate professional license required.", "Illustrative compensation only", inventory, excel, communication);
        Vacancy(mabini, "Pharmacy Inventory Clerk", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSPHARM", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(mabini, "Supervised Pharmacy Practicum", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSPHARM", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(mabini, "Licensed Physical Therapist", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSPT", "Applicable active PRC professional license", 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Active appropriate professional license required.", "Illustrative compensation only", rehab, excel, communication);
        Vacancy(mabini, "Rehabilitation Scheduling Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSPT", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(mabini, "Supervised Rehabilitation Practicum", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSPT", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(mabini, "Licensed Radiologic Technologist", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSRT", "Applicable active PRC professional license", 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Active appropriate professional license required.", "Illustrative compensation only", imaging, excel, communication);
        Vacancy(mabini, "Imaging Records Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSRT", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(mabini, "Supervised Imaging Practicum", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSRT", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(mabini, "Licensed Nutritionist-Dietitian", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSND", "Applicable active PRC professional license", 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Active appropriate professional license required.", "Illustrative compensation only", nutrition, excel, communication);
        Vacancy(mabini, "Food Service Records Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSND", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(mabini, "Supervised Nutrition Practicum", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSND", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(sinag, "Administrative Services Associate", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BPA", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", reporting, excel, communication);
        Vacancy(sinag, "Office Support Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BPA", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(sinag, "Public Administration Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BPA", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(mabini, "Research Assistant", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "BSBIO", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", lab, excel, communication);
        Vacancy(mabini, "Research Data Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "BSBIO", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(mabini, "Biology Research Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "BSBIO", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);
        Vacancy(tanglaw, "Customer Operations Associate", "Metro Manila · Onsite", EmploymentType.FullTime, 24000, 32000, "Monthly", 1, 60,
            "OTHER", null, 1, "Support daily professional operations, maintain accurate records and coordinate assigned work with the team.", "Relevant degree and demonstrated competency. Portfolio or relevant experience preferred.", "Illustrative compensation only", customer, excel, communication);
        Vacancy(tanglaw, "Customer Support Assistant", "Metro Manila · Hybrid", EmploymentType.PartTime, 120, 160, "Hourly", 1, 60,
            "OTHER", null, 0, "Provide administrative or operational support on an agreed flexible schedule, with training and regular supervision.", "Available for 12–20 hours weekly; no independent regulated clinical tasks.", "Illustrative compensation only", excel, communication, teamwork);
        Vacancy(tanglaw, "General Operations Intern", "Metro Manila · Onsite", EmploymentType.Internship, 4000, 6000, "Monthly", 1, 60,
            "OTHER", null, 0, "Complete supervised learning assignments, maintain a training log and receive mentor feedback.", "School endorsement and approved training agreement required. No independent regulated work.", "Illustrative compensation only", teamwork, communication, problem);

        // Additional fictional career opportunities; six distinct roles for every registration program.
        // Do not add extra accounts or feed interactions for these job-only records.
        var originalJobCount = jobs.Count;
        void CareerExamples(Employer employer, string program, string[] titles, string[] skillNames)
        {
            var roleSkills = skillNames.Select(name => SkillNamed(name, Category.Technical)).ToArray();
            for (var i = 0; i < titles.Length; i++)
            {
                var type = i < 2 ? EmploymentType.FullTime : i < 4 ? EmploymentType.PartTime : EmploymentType.Internship;
                var fullTime = type == EmploymentType.FullTime;
                var partTime = type == EmploymentType.PartTime;
                var location = i % 2 == 0 ? "Quezon City · Onsite" : "Metro Manila · Onsite";
                Vacancy(employer, titles[i], location, type, fullTime ? 22000 : partTime ? 120 : 4000,
                    fullTime ? 30000 : partTime ? 180 : 7000, partTime ? "Hourly" : "Monthly", 12 + i, 180,
                    program, null, 0,
                    $"Explore a {titles[i]} career scenario. Assist with {skillNames[i % skillNames.Length].ToLowerInvariant()}, maintain accurate records and coordinate with a designated supervisor. No independent regulated clinical or licensed professional duties.",
                    fullTime ? "Relevant degree or equivalent training; entry-level applicants welcome." : partTime ? "Flexible schedule, 12–20 hours weekly; training and supervision provided." : "School endorsement and approved training agreement required; supervised learning only.",
                    "Illustrative compensation and training arrangements only; not an actual employment offer.", roleSkills);
            }
        }
        CareerExamples(lakandula, "BSIT", ["QA Analyst", "Systems Support Associate", "Website Content Assistant", "IT Helpdesk Assistant", "Software Testing Intern", "Network Operations Intern"], ["API Integration", "Software Testing", "IT Asset Management"]);
        CareerExamples(tanglaw, "BSBA", ["Business Operations Associate", "Marketing Coordinator", "Sales Support Assistant", "Market Research Assistant", "Business Development Intern", "Operations Planning Intern"], ["Business Operations", "Market Research", "Sales Administration"]);
        CareerExamples(sampaguita, "BSHM", ["Guest Services Associate", "Banquet Operations Coordinator", "Cafe Service Assistant", "Events Support Assistant", "Hotel Operations Intern", "Catering Operations Intern"], ["Guest Relations", "Event Coordination", "Hospitality Operations"]);
        CareerExamples(lakbay, "BSTM", ["Travel Operations Associate", "Tour Services Coordinator", "Booking Support Assistant", "Travel Content Assistant", "Tour Operations Intern", "Travel Documentation Intern"], ["Travel Documentation", "Itinerary Planning", "Tour Operations"]);
        CareerExamples(mabini, "BSN", ["Healthcare Records Associate", "Patient Services Coordinator", "Clinic Reception Assistant", "Health Records Assistant", "Hospital Administration Intern", "Supervised Nursing Education Practicum"], ["Health Records Management", "Medical Terminology", "Clinical Documentation"]);
        CareerExamples(sinag, "BSPsych", ["People Operations Associate", "Research Project Coordinator", "Survey Data Assistant", "Recruitment Scheduling Assistant", "People Operations Intern", "Behavioral Research Intern"], ["Interview Scheduling", "Research Methods", "Employee Engagement"]);
        CareerExamples(dalisay, "BSA", ["Accounts Payable Associate", "Payroll Associate", "Invoice Processing Assistant", "Accounting Records Assistant", "Audit Support Intern", "Finance Operations Intern"], ["Accounts Reconciliation", "Payroll Administration", "Invoice Processing"]);
        CareerExamples(mabini, "BSMT", ["Laboratory Records Associate", "Laboratory Supply Coordinator", "Lab Inventory Assistant", "Laboratory Data Assistant", "Laboratory Administration Intern", "Supervised Laboratory Quality Practicum"], ["Specimen Documentation", "Laboratory Inventory", "Quality Documentation"]);
        CareerExamples(mabini, "BSPHARM", ["Pharmacy Inventory Associate", "Pharmaceutical Supply Coordinator", "Pharmacy Stock Assistant", "Supply Records Assistant", "Pharmacy Administration Intern", "Supervised Pharmacy Inventory Practicum"], ["Pharmaceutical Inventory", "Stock Documentation", "Supply Chain Records"]);
        CareerExamples(mabini, "BSPT", ["Rehabilitation Services Associate", "Therapy Operations Coordinator", "Therapy Reception Assistant", "Accessibility Program Assistant", "Rehabilitation Administration Intern", "Supervised Therapy Observation Practicum"], ["Rehabilitation Documentation", "Appointment Coordination", "Accessibility Support"]);
        CareerExamples(mabini, "BSRT", ["Imaging Records Associate", "Radiology Operations Coordinator", "Imaging Scheduling Assistant", "Imaging Inventory Assistant", "Radiology Administration Intern", "Supervised Imaging Observation Practicum"], ["Imaging Documentation", "Records Indexing", "Equipment Inventory"]);
        CareerExamples(mabini, "BSND", ["Food Service Operations Associate", "Nutrition Program Coordinator", "Menu Records Assistant", "Food Inventory Assistant", "Food Service Administration Intern", "Supervised Nutrition Education Practicum"], ["Menu Documentation", "Food Inventory", "Food Safety Records"]);
        CareerExamples(sinag, "BPA", ["Program Administration Associate", "Community Program Coordinator", "Records Support Assistant", "Community Outreach Assistant", "Public Service Operations Intern", "Program Documentation Intern"], ["Records Administration", "Program Coordination", "Public Service Documentation"]);
        CareerExamples(mabini, "BSBIO", ["Research Operations Associate", "Science Project Coordinator", "Field Data Assistant", "Literature Review Assistant", "Research Documentation Intern", "Supervised Biology Fieldwork Intern"], ["Research Documentation", "Field Data Collection", "Scientific Literature Review"]);
        CareerExamples(tanglaw, "OTHER", ["Office Operations Associate", "Service Operations Coordinator", "Document Processing Assistant", "Customer Operations Assistant", "Office Administration Intern", "Service Operations Intern"], ["Office Coordination", "Customer Operations", "Digital Documentation"]);

        // ---------- Students and alumni ----------
        var year = now.Year;
        Student StudentProfile(User user, string number, string program, decimal gwa, string resume) => new()
        {
            UserId = user.Id, StudentIdNumber = $"{(year - 2000 - 4):00}-{RosterPrefix}{number}", Program = program, YearLevel = YearLevel.Graduating,
            Gwa = gwa, GraduationDate = new DateOnly(year, 6, 20), ResumeText = resume
        };
        var students = new[]
        {
            StudentProfile(studentUsers[0], "10001", "BSIT", 1.45m, "Andrea Lim · BS Information Technology, World Citi Colleges\nCapstone: online enrollment system for a barangay daycare (C#, ASP.NET, SQL Server).\nSkills: C#, SQL, Git, JavaScript, HTML, CSS, Problem Solving.\nOJT: web development intern, 486 hours."),
            StudentProfile(studentUsers[1], "10002", "BSIT", 2.10m, "Carlo Bautista · BS Information Technology\nHelp desk OJT at the campus IT office: imaging laptops, cabling, account resets.\nSkills: Technical Support, Networking, Communication, Customer Service."),
            StudentProfile(studentUsers[2], "10003", "BSHM", 1.80m, "Bea Navarro · BS Hospitality Management\nOJT: front office and banquet operations, 600 hours.\nSkills: Front Office Operations, Food and Beverage Service, Customer Service, English."),
            StudentProfile(studentUsers[3], "10004", "BSTM", 2.00m, "Joshua Ramos · BS Tourism Management\nOrganized a three-day Bicol educational tour for 45 students.\nSkills: Tour Packaging, Ticketing and Reservations, Customer Service, Sales."),
            StudentProfile(studentUsers[4], "10005", "BSN", 1.60m, "Patricia Gomez · BS Nursing\nRelated learning experience in medical-surgical, pediatric and community health.\nSkills: Patient Care, Vital Signs Monitoring, Communication, Teamwork."),
            StudentProfile(studentUsers[5], "10006", "BSA", 1.75m, "Miguel Torres · BS Accountancy\nInternship with an audit firm: vouching, bank reconciliation, working papers.\nSkills: Bookkeeping, Microsoft Excel, Financial Reporting, Data Analysis."),
            StudentProfile(studentUsers[6], "10007", "BSPsych", 1.90m, "Nicole Aquino · BS Psychology\nPracticum with an HR department: screening, scheduling interviews and administering tests.\nSkills: Recruitment, Psychological Assessment, Communication, English.")
        };
        var studentSkills = new (Student Student, Skill[] Skills)[]
        {
            (students[0], [csharp, sql, git, js, html, css, problem]),
            (students[1], [support, networking, communication, customer]),
            (students[2], [frontOffice, fnb, customer, english, communication]),
            (students[3], [tours, reservations, customer, sales]),
            (students[4], [patientCare, vitals, communication, teamwork]),
            (students[5], [bookkeeping, excel, reporting, dataAnalysis]),
            (students[6], [recruitment, assessment, communication, english])
        };
        var certifications = new[]
        {
            new Certification { StudentId = students[0].Id, Name = "Cisco CCNA: Introduction to Networks", IssuingAuthority = "Cisco Networking Academy", DateIssued = now.AddMonths(-7), CredentialId = "NETACAD-ITN-48213" },
            new Certification { StudentId = students[1].Id, Name = "TESDA NC II Computer Systems Servicing", IssuingAuthority = "TESDA", DateIssued = now.AddMonths(-10), ExpiryDate = now.AddYears(4), CredentialId = "CSS-NCII-1307-552" },
            new Certification { StudentId = students[2].Id, Name = "TESDA NC II Food and Beverage Services", IssuingAuthority = "TESDA", DateIssued = now.AddMonths(-5), ExpiryDate = now.AddYears(5), CredentialId = "FBS-NCII-0921-118" },
            new Certification { StudentId = students[4].Id, Name = "Basic Life Support (BLS)", IssuingAuthority = "Philippine Red Cross", DateIssued = now.AddMonths(-3), ExpiryDate = now.AddYears(2), CredentialId = "BLS-QC-77310" },
            new Certification { StudentId = students[5].Id, Name = "Microsoft Office Specialist: Excel Associate", IssuingAuthority = "Microsoft", DateIssued = now.AddMonths(-4), CredentialId = "MOS-EXL-5520" }
        };
        var alumni = new[]
        {
            new Alumni { UserId = alumniUsers[0].Id, Program = "BSIT", GraduationDate = new DateOnly(year - 2, 1, 1), CurrentEmployer = "Lakandula Software Labs", CurrentPosition = "Software Engineer",
                SkillsSummary = "C#, SQL, JavaScript, Git, Problem Solving", ResumeText = "Rafael Cruz · Software Engineer\nBuilds ASP.NET Core APIs and SQL reporting. Skills: C#, SQL, JavaScript, Git." },
            new Alumni { UserId = alumniUsers[1].Id, Program = "BSHM", GraduationDate = new DateOnly(year - 3, 1, 1), CurrentEmployer = "The Sampaguita Grove Hotel", CurrentPosition = "Guest Relations Officer",
                SkillsSummary = "Front Office Operations, Customer Service, English, Communication", ResumeText = "Danica Soriano · Guest Relations Officer\nSkills: Front Office Operations, Customer Service, English." },
            new Alumni { UserId = alumniUsers[2].Id, Program = "BSBA", GraduationDate = new DateOnly(year - 1, 1, 1), CurrentEmployer = null, CurrentPosition = null,
                SkillsSummary = "Customer Service, Sales, Microsoft Excel, Communication, Digital Marketing", ResumeText = "Kevin Manalo · BS Business Administration\nSales associate experience. Skills: Customer Service, Sales, Microsoft Excel, Digital Marketing." }
        };
        var history = new[]
        {
            new EmploymentHistory { AlumniId = alumni[0].Id, CompanyName = "Lakandula Software Labs", Position = "Software Engineer", StartDate = new DateOnly(year - 1, 3, 1), IsCurrent = true, Responsibilities = "Builds and maintains ASP.NET Core APIs for the school records platform." },
            new EmploymentHistory { AlumniId = alumni[0].Id, CompanyName = "Lakandula Software Labs", Position = "Junior Developer", StartDate = new DateOnly(year - 2, 7, 1), EndDate = new DateOnly(year - 1, 2, 28), Responsibilities = "Fixed reported bugs and wrote SQL reports." },
            new EmploymentHistory { AlumniId = alumni[1].Id, CompanyName = "The Sampaguita Grove Hotel", Position = "Guest Relations Officer", StartDate = new DateOnly(year - 2, 1, 15), IsCurrent = true, Responsibilities = "Handles VIP arrivals and guest feedback." },
            new EmploymentHistory { AlumniId = alumni[2].Id, CompanyName = "Tanglaw Contact Solutions", Position = "Customer Service Associate", StartDate = new DateOnly(year - 1, 6, 1), EndDate = new DateOnly(year, 1, 31), Responsibilities = "Answered retail customer chats and emails." }
        };
        var roster = students.Zip(studentUsers).Select(pair => new AcademicRecord
        {
            StudentIdNumber = pair.First.StudentIdNumber, FirstName = pair.Second.FirstName, LastName = pair.Second.LastName, Program = pair.First.Program,
            YearLevel = pair.First.YearLevel, GraduationDate = pair.First.GraduationDate, Gwa = pair.First.Gwa
        }).Concat(alumni.Zip(alumniUsers).Select((pair, i) => new AcademicRecord
        {
            StudentIdNumber = $"{(pair.First.GraduationDate.Year - 2000 - 4):00}-{RosterPrefix}2000{i + 1}", FirstName = pair.Second.FirstName, LastName = pair.Second.LastName,
            Program = pair.First.Program, GraduationDate = new DateOnly(pair.First.GraduationDate.Year, 6, 20), Graduated = true
        })).ToList();

        // ---------- Applications, inbox and placements ----------
        JobPosting Job(string title) => jobs.Single(j => j.Job.Title == title).Job;
        Employer EmployerOf(JobPosting job) => companies.Single(c => c.Id == job.EmployerId);
        User OwnerOf(JobPosting job) => recruiters.Single(r => r.Id == EmployerOf(job).UserId);
        var applications = new List<RecruitmentApplication>();
        var conversations = new List<Conversation>();
        var messages = new List<InboxMessage>();
        void Apply(User candidate, string jobTitle, string status, int daysAgo, string note, string? resume, params string[] thread)
        {
            var job = Job(jobTitle);
            var app = new RecruitmentApplication
            {
                CandidateUserId = candidate.Id, CandidateName = candidate.FullName, JobId = job.Id, Status = status, CoverNote = note, ResumeText = resume,
                CreatedAt = now.AddDays(-daysAgo), UpdatedAt = now.AddDays(-Math.Max(0, daysAgo - 3))
            };
            applications.Add(app);
            if (thread.Length == 0) return;
            var owner = OwnerOf(job);
            var conversation = new Conversation { OwnerUserId = candidate.Id, EmployerUserId = owner.Id, ApplicationId = app.Id, Kind = "Recruitment", Subject = job.Title + " · " + EmployerOf(job).CompanyName };
            conversations.Add(conversation);
            for (var i = 0; i < thread.Length; i++)
            {
                var fromEmployer = i % 2 == 0;
                var sender = fromEmployer ? owner : candidate;
                messages.Add(new InboxMessage { ConversationId = conversation.Id, SenderUserId = sender.Id, SenderName = fromEmployer ? $"{sender.FullName} · {EmployerOf(job).CompanyName}" : sender.FullName, Body = thread[i], CreatedAt = now.AddDays(-daysAgo + 2).AddHours(i * 5) });
            }
        }
        Apply(studentUsers[0], "Junior .NET Developer", "Interview", 6, "I built our capstone enrollment system in ASP.NET and SQL Server and would love to keep growing in C#. I can start after graduation in June.", students[0].ResumeText,
            "Hi Andrea, thanks for applying. We'd like to invite you to a technical interview on Thursday at 2:00 PM at our Eastwood office. Please bring a laptop with your capstone project.",
            "Thank you! Thursday at 2:00 PM works for me. I'll bring my laptop and capstone files.",
            "Great. Ask for Paolo at the 12th floor reception. See you then.");
        Apply(studentUsers[0], "Software Development Intern", "Hired", 30, "I need to complete 486 OJT hours this semester and I'm interested in your web team.", students[0].ResumeText,
            "Congratulations, Andrea! You've been accepted for our internship. Your first day is Monday, 8:30 AM. Please bring your school endorsement letter.",
            "Thank you so much! I'll be there on Monday with the endorsement letter.");
        Apply(studentUsers[1], "Technical Support Representative", "Shortlisted", 4, "I handled laptop imaging and account resets during my OJT at the campus IT office and I'm comfortable working nights.", students[1].ResumeText,
            "Hi Carlo, you're shortlisted. Our recruiter will call you this week to schedule an online English assessment.");
        Apply(studentUsers[1], "IT Support Specialist", "Under review", 3, "I hold a TESDA NC II in Computer Systems Servicing and have help desk OJT experience.", null);
        Apply(studentUsers[2], "Front Desk Agent", "Offered", 12, "My 600-hour OJT was at a front office and banquet team. I enjoy welcoming guests and I'm open to rotating shifts.", students[2].ResumeText,
            "Hi Bea, we're happy to offer you the Front Desk Agent role. The offer letter is attached to your email. Could you confirm by Friday?",
            "Thank you so much! I'm reviewing the offer and will confirm before Friday.");
        Apply(studentUsers[2], "Food and Beverage Service Trainee", "Hired", 40, "I'd like to complete my F&B rotation with your banquet team.", null);
        Apply(studentUsers[3], "Travel Consultant", "Submitted", 2, "I organized a three-day Bicol tour for 45 classmates, from budgeting to bookings. I'd love to plan trips professionally.", students[3].ResumeText);
        Apply(studentUsers[4], "Staff Nurse (Medical-Surgical Ward)", "Interview", 5, "I'm taking the November board exam and I'm interested in your nurse residency program.", students[4].ResumeText,
            "Hi Patricia, please come for a panel interview and ward tour next Tuesday at 9:00 AM. Bring a copy of your transcript and BLS card.");
        Apply(studentUsers[5], "Junior Accountant", "Under review", 6, "My internship covered bank reconciliations and working papers. I plan to take the CPA board exam next year.", students[5].ResumeText);
        Apply(studentUsers[6], "Recruitment Associate", "Submitted", 1, "During my practicum I screened applicants and administered pre-employment tests for an HR team.", students[6].ResumeText);
        Apply(alumniUsers[2], "Customer Service Associate (Non-voice)", "Rejected", 20, "I have seven months of chat support experience and I'm looking for a day-shift role.", alumni[2].ResumeText,
            "Hi Kevin, thank you for your interest. We've moved forward with other candidates for this batch, but we'll keep your application for future openings.");
        Apply(alumniUsers[2], "Tourism Marketing Intern", "Withdrawn", 15, "I'd like to move into digital marketing.", null);
        var placements = new[]
        {
            new PlacementRecord { StudentId = students[0].Id, JobPostingId = Job("Software Development Intern").Id, PlacementDate = now.AddDays(-22), PlacementStatus = PlacementStatus.Internship, Notes = "OJT placement, 486 hours." },
            new PlacementRecord { StudentId = students[2].Id, JobPostingId = Job("Food and Beverage Service Trainee").Id, PlacementDate = now.AddDays(-35), PlacementStatus = PlacementStatus.Internship, Notes = "F&B rotation completed." },
            new PlacementRecord { StudentId = students[2].Id, JobPostingId = Job("Front Desk Agent").Id, PlacementDate = now.AddDays(-2), PlacementStatus = PlacementStatus.Pending, Notes = "Offer sent; waiting for the candidate's reply." }
        };
        var support1 = new Conversation { OwnerUserId = studentUsers[3].Id, Kind = "Support", Subject = "Endorsement letter for OJT" };
        conversations.Add(support1);
        messages.Add(new InboxMessage { ConversationId = support1.Id, SenderUserId = studentUsers[3].Id, SenderName = studentUsers[3].FullName, Body = "Good morning! May I request an endorsement letter for my OJT at a travel agency in Makati?", CreatedAt = now.AddDays(-3) });
        messages.Add(new InboxMessage { ConversationId = support1.Id, SenderUserId = office.Id, SenderName = "WCC Placement Office", Body = "Good morning, Joshua. Please send the company's name, address and your supervisor's name. The letter will be ready for pick-up in two working days.", CreatedAt = now.AddDays(-3).AddHours(2) });

        // ---------- Feed ----------
        var posts = new List<FeedPost>();
        FeedPost Post(User author, Employer? employer, string body, int hoursAgo, JobPosting? job = null)
        {
            var post = new FeedPost { AuthorUserId = author.Id, EmployerId = employer?.Id, Body = "[DEMO] Fictional announcement for system demonstration only.\n\n" + body, JobId = job?.Id, CreatedAt = now.AddHours(-hoursAgo) };
            posts.Add(post);
            return post;
        }
        var p1 = Post(recruiters[0], lakandula, "We're hiring Junior .NET Developers! 💻\n\nOur school records platform now serves 40 campuses and we're growing the team. If you enjoy C# and SQL and want a senior mentor from day one, apply below. Fresh graduates are welcome.", 20, Job("Junior .NET Developer"));
        var p2 = Post(office, null, "📢 WCC Job Fair 2026\n\nMore than 25 partner companies will be at the Aurora Boulevard campus gymnasium on the last Friday of the month, 9:00 AM to 4:00 PM. Bring printed copies of your resume and wear business casual. Graduating students and alumni are welcome.", 30);
        var p3 = Post(recruiters[2], sampaguita, "Congratulations to our newest batch of hospitality trainees from World Citi Colleges! 🎉 Twelve students just finished their 600-hour rotation across front office, F&B and housekeeping. We're opening Front Desk Agent roles for graduating students.", 52, Job("Front Desk Agent"));
        var p4 = Post(recruiters[1], tanglaw, "Open house this Saturday at our Ortigas site! Walk in from 10 AM to 3 PM for an on-the-spot initial interview for Technical Support and Customer Service roles. No experience needed; paid training provided.", 70, Job("Technical Support Representative"));
        var p5 = Post(recruiters[4], mabini, "New nurse residency batch opens next month. Our 12-month program rotates you through medical-surgical, ER and OPD with a preceptor. New board passers, we'd love to meet you.", 96, Job("Staff Nurse (Medical-Surgical Ward)"));
        var p6 = Post(office, null, "Reminder for graduating students: upload your updated resume and complete your profile before the job fair. Employers can only see your profile when you apply to their vacancy.", 120);
        var p7 = Post(recruiters[6], sinag, "Tip from our recruiters: in your cover note, connect one project or practicum experience to the job you're applying for. Two or three specific sentences beat a long generic letter.", 150);
        var p8 = Post(recruiters[3], lakbay, "Our team just came back from scouting new island packages in Siargao and Bohol 🏝️ We're looking for a Tourism Marketing Intern to help tell these stories.", 200, Job("Tourism Marketing Intern"));
        var p9 = Post(recruiters[5], dalisay, "Tax season is coming. We're adding a Junior Accountant to our SME team, with paid review leave for the CPA board exam.", 230, Job("Junior Accountant"));
        foreach (var (entry, index) in jobs.Take(originalJobCount).Skip(15).Where(j => j.Job.EmploymentType == EmploymentType.Internship).Select((entry, index) => (entry, index)))
        {
            var employer = companies.Single(c => c.Id == entry.Job.EmployerId);
            var recruiter = recruiters.Single(r => r.Id == employer.UserId);
            Post(recruiter, employer, $"Career training spotlight: {entry.Job.Title}. Learn with a mentor, build practical skills and review the program requirements in this sample vacancy.", 240 + index, entry.Job);
        }
        var feedComments = new List<FeedComment>();
        void Comment(FeedPost post, User author, string body, int hoursAgo) =>
            feedComments.Add(new FeedComment { PostId = post.Id, AuthorUserId = author.Id, AuthorName = author.FullName, Body = body, CreatedAt = now.AddHours(-hoursAgo) });
        Comment(p1, studentUsers[0], "Applied! Excited to show you our capstone project.", 18);
        Comment(p1, alumniUsers[0], "Great team to start your career with. Happy to answer questions from WCC juniors.", 16);
        Comment(p2, studentUsers[3], "Will there be travel and tourism companies too?", 27);
        Comment(p2, studentUsers[2], "See you there! 🙌", 26);
        Comment(p3, studentUsers[2], "Thank you for the amazing training, Sampaguita Grove team!", 50);
        Comment(p4, studentUsers[1], "Is the open house for fresh graduates too?", 66);
        Comment(p5, studentUsers[4], "Looking forward to applying after the board exam.", 90);
        Comment(p7, studentUsers[6], "Very helpful, thank you!", 140);
        var reactions = new List<FeedReaction>();
        var everyone = studentUsers.Concat(alumniUsers).ToArray();
        foreach (var (post, index) in posts.Select((p, i) => (p, i)))
            foreach (var user in everyone.Where((_, i) => (i + index) % 3 != 0))
                reactions.Add(new FeedReaction { PostId = post.Id, UserId = user.Id, CreatedAt = post.CreatedAt.AddHours(1) });
        var follows = new List<CompanyFollow>
        {
            new() { EmployerId = lakandula.Id, UserId = studentUsers[0].Id }, new() { EmployerId = lakandula.Id, UserId = studentUsers[1].Id },
            new() { EmployerId = tanglaw.Id, UserId = studentUsers[1].Id }, new() { EmployerId = sampaguita.Id, UserId = studentUsers[2].Id },
            new() { EmployerId = lakbay.Id, UserId = studentUsers[3].Id }, new() { EmployerId = mabini.Id, UserId = studentUsers[4].Id },
            new() { EmployerId = dalisay.Id, UserId = studentUsers[5].Id }, new() { EmployerId = sinag.Id, UserId = studentUsers[6].Id }
        };

        // ---------- Save ----------
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.Users.AddRange(new[] { office }.Concat(recruiters).Concat(studentUsers).Concat(alumniUsers));
        db.Employers.AddRange(companies);
        db.EmployerVerifications.AddRange(companies.Select(c => new EmployerVerification { EmployerId = c.Id, Verified = true, ReviewedBy = actorUserId }));
        db.JobPostings.AddRange(jobs.Select(j => j.Job));
        db.JobApprovals.AddRange(jobs.Select(j => new JobApproval { JobId = j.Job.Id, Approved = true, ReviewedBy = actorUserId, Note = "Approved" }));
        db.JobSkills.AddRange(jobs.SelectMany(j => j.Skills.Select((skill, i) => new JobSkill { JobPostingId = j.Job.Id, SkillId = skill.Id, IsRequired = i < 3, MinimumProficiencyLevel = 2 })));
        db.Students.AddRange(students);
        db.StudentSkills.AddRange(studentSkills.SelectMany(s => s.Skills.Select((skill, i) => new StudentSkill { StudentId = s.Student.Id, SkillId = skill.Id, ProficiencyLevel = 3 + (i % 2), YearsOfExperience = i % 3 == 0 ? 1 : 0 })));
        db.Certifications.AddRange(certifications);
        db.Alumni.AddRange(alumni);
        db.EmploymentHistories.AddRange(history);
        // Never overwrite a roster row that is already there; a sample student whose ID is taken just stays unverified.
        var wanted = roster.Select(r => r.StudentIdNumber).ToList();
        var taken = (await db.AcademicRecords.Where(r => wanted.Contains(r.StudentIdNumber)).Select(r => r.StudentIdNumber).ToListAsync(ct)).ToHashSet();
        db.AcademicRecords.AddRange(roster.Where(r => !taken.Contains(r.StudentIdNumber)));
        db.RecruitmentApplications.AddRange(applications);
        db.Conversations.AddRange(conversations);
        db.InboxMessages.AddRange(messages);
        db.PlacementRecords.AddRange(placements);
        db.FeedPosts.AddRange(posts);
        db.FeedComments.AddRange(feedComments);
        db.FeedReactions.AddRange(reactions);
        db.CompanyFollows.AddRange(follows);
        db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = actorUserId, Action = "Sample data added", Target = $"{1 + recruiters.Length + studentUsers.Length + alumniUsers.Length} sample accounts" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var lines = new List<string>
        {
            "JOBMATCHAI SAMPLE ACCOUNTS - FICTIONAL PEOPLE AND COMPANIES",
            "Keep this file private. It is deleted when sample data is removed.",
            "",
            "Password for every account below: " + password,
            ""
        };
        lines.AddRange(recruiters.Select(u => $"Employer  {u.Email}  ({companies.Single(c => c.UserId == u.Id).CompanyName})"));
        lines.AddRange(studentUsers.Select(u => $"Student   {u.Email}  ({students.Single(s => s.UserId == u.Id).Program})"));
        lines.AddRange(alumniUsers.Select(u => $"Alumni    {u.Email}  ({alumni.Single(a => a.UserId == u.Id).Program})"));
        lines.Add("");
        lines.Add("Placement Office announcements are posted by an inactive account that cannot sign in.");
        Directory.CreateDirectory(DataDirectory);
        var path = Path.Combine(DataDirectory, CredentialsFile);
        await File.WriteAllLinesAsync(path, lines, ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        logger.LogInformation("Added sample data: {Companies} companies, {Jobs} vacancies, {Students} students, {Alumni} alumni", companies.Length, jobs.Count, students.Length, alumni.Length);
        return await StatusAsync(ct);
    }
}
