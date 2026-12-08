using JobMatchAI.Domain.Entities;
using JobMatchAI.Domain.Enums;
using JobMatchAI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Middleware;

public static class FourDemoVacancies
{
    private sealed record Vacancy(string Title, string Alias, string Programs, string? License, string Qualifications, string? Preferred, string[] Skills);
    private static readonly Vacancy[] Rows =
    [
        new("IT Officer", "talent.lakandula", "BSIT; BS Computer Science; ICT", null,
            "Bachelor's degree in IT, Computer Science, ICT or a related field. At least 3 years in IT support or technical services. Knowledge of computer hardware, software, networking and troubleshooting. Proficiency in Microsoft Office. Good communication, analytical and problem-solving skills. Maintain confidentiality and protect company information.", null,
            ["Technical Support", "Computer Hardware", "Software Troubleshooting", "Networking", "Microsoft Office", "Communication", "Analytical Skills", "Problem Solving", "Information Security"]),
        new("Pharmacist", "nursing.mabiniridge", "BSPHARM; BPharm", "Pharmacist Professional License",
            "Bachelor's degree in Pharmacy or equivalent recognized qualification. Valid practising license or certificate where required. At least 3 years as a pharmacist. Knowledge of medicines, prescriptions, drug interactions, pharmaceutical laws and regulations. Retail pharmacy experience is an advantage.", "Retail pharmacy experience",
            ["Pharmaceutical Knowledge", "Prescription Handling", "Drug Interactions", "Pharmaceutical Regulations"]),
        new("Assistant Store Manager", "hr.tanglaw", "BSBA; Business Management; Retail Management", null,
            "Bachelor's degree in Business Management, Business Administration, Retail Management or related field. At least 3 years of retail or supervisory experience. Leadership, team management, inventory control, merchandising and store operations. Monitor sales and achieve targets. Good communication, organizational and problem-solving skills. Honest, responsible and customer-focused.", null,
            ["Leadership", "Team Management", "Inventory Management", "Merchandising", "Store Operations", "Sales", "Communication", "Organizational Skills", "Problem Solving", "Customer Service"]),
        new("Cafe and Bakery Manager", "people.sampaguita", "BSHM; Food and Beverage Management", null,
            "Bachelor's degree in Hospitality Management or Food and Beverage Management. At least 3 years in cafe, bakery, restaurant or food service operations. Experience in food preparation, baking, stock control and staff supervision. Knowledge of food safety, hygiene and sanitation. Commercial Cookery, Baking and Patisserie or Food Preparation certificate and supervisory experience are advantages, not requirements.", "Commercial Cookery, Baking and Patisserie or Food Preparation certificate; supervisory experience",
            ["Food Preparation", "Baking Operations", "Inventory Management", "Staff Supervision", "Food Safety", "Food Hygiene", "Sanitation", "Food Service Operations"])
    ];
    public static async Task RunAsync(AppDbContext db, IConfiguration config, string dataDirectory)
    {
        if (config["JobMatch:AutoDemo"] != "true" || !string.Equals(Path.GetFileName(dataDirectory), "DefenseDemo", StringComparison.OrdinalIgnoreCase) || !string.Equals(Path.GetFileName(Path.GetDirectoryName(dataDirectory)), "Data", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Import is restricted to the isolated Data/DefenseDemo database.");
        var demoUsers = await db.Users.Where(u => u.Email.EndsWith("@" + SampleData.Domain)).ToListAsync();
        var actor = demoUsers.SingleOrDefault(u => u.Email == "placement-office@" + SampleData.Domain) ?? throw new InvalidOperationException("Initialize the demo workspace first.");
        var employers = await db.Employers.ToListAsync();
        var catalog = await db.Skills.ToListAsync();
        var soft = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Communication", "Analytical Skills", "Problem Solving", "Leadership", "Team Management", "Organizational Skills", "Customer Service" };
        await using var tx = await db.Database.BeginTransactionAsync();
        int added = 0;
        foreach (var row in Rows)
        {
            var owner = demoUsers.SingleOrDefault(u => u.Email == row.Alias + "@" + SampleData.Domain) ?? throw new InvalidOperationException("Missing demo recruiter: " + row.Alias);
            var employer = employers.Single(e => e.UserId == owner.Id && e.CompanyName.StartsWith("[DEMO] ", StringComparison.Ordinal));
            if (!await db.EmployerVerifications.AnyAsync(v => v.EmployerId == employer.Id && v.Verified)) throw new InvalidOperationException("Demo employer must have a simulated approval.");
            if (await db.JobPostings.AnyAsync(j => j.EmployerId == employer.Id && j.Title == row.Title)) continue;
            var job = new JobPosting { EmployerId = employer.Id, Title = row.Title, Location = "Demo location (not supplied)", EmploymentType = EmploymentType.FullTime, Deadline = DateTime.UtcNow.AddDays(30), IsActive = true, MinExperienceYears = 3, Description = "DEMO VACANCY — fictional recruitment exercise, not a real job offer. " + row.Qualifications, Requirements = "Program: " + row.Programs + "\n" + (row.License == null ? "" : "Certifications: " + row.License + "\n") + row.Qualifications, PreferredSkills = row.Preferred };
            db.JobPostings.Add(job);
            db.JobApprovals.Add(new JobApproval { JobId = job.Id, Approved = true, ReviewedBy = actor.Id, Note = "Simulated approval — demo only" });
            foreach (var name in row.Skills)
            {
                var skill = catalog.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
                if (skill == null) { skill = new Skill { Name = name, Category = soft.Contains(name) ? Category.Soft : name == "Microsoft Office" ? Category.Tool : Category.Technical, Description = "Demo vacancy skill" }; catalog.Add(skill); db.Skills.Add(skill); }
                db.JobSkills.Add(new JobSkill { JobPostingId = job.Id, SkillId = skill.Id, IsRequired = true });
            }
            added++;
        }
        if (added > 0) db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = actor.Id, Action = "Imported four-role demo vacancy pack", Target = $"{added} fictional vacancies" });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Console.WriteLine($"Demo import complete: {added} added, {Rows.Length - added} already present.");
    }
}
