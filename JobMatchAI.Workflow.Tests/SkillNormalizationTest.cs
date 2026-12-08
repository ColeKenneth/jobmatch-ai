using JobMatchAI.Application.Services.Implementations;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

internal static class SkillNormalizationTest
{
    public static async Task RunAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var account = new User { Email = "normalization@example.test" };
        var student = new Student { UserId = account.Id };
        var sql = new Skill { Name = "SQL" };

        await using (var db = new AppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.AddRange(account, student, sql);
            await db.SaveChangesAsync();

            var service = new SkillNormalizationService(NullLogger<SkillNormalizationService>.Instance, db);
            await service.NormalizeAndLinkSkillAsync(student.Id, ["SQL", "Microsoft Excel", "C#"]);
        }

        await using (var db = new AppDbContext(options))
        {
            await AssertSkillsAsync(db, student.Id, sql.Id);
            var service = new SkillNormalizationService(NullLogger<SkillNormalizationService>.Instance, db);
            await service.NormalizeAndLinkSkillAsync(student.Id, [" sql ", "SQL", "MICROSOFT EXCEL", "C#"]);
        }

        await using (var db = new AppDbContext(options))
            await AssertSkillsAsync(db, student.Id, sql.Id);

        Console.WriteLine("PASS: Skill normalization links existing SQL and creates exactly three unique skills and links.");
    }

    private static async Task AssertSkillsAsync(AppDbContext db, Guid studentId, Guid sqlId)
    {
        var catalog = await db.Skills.ToListAsync();
        var skillIds = await db.StudentSkills.Where(link => link.StudentId == studentId)
            .Select(link => link.SkillId).ToListAsync();
        string[] expectedNames = ["SQL", "Microsoft Excel", "C#"];

        if (catalog.Count != 3 || skillIds.Count != 3 || !skillIds.Contains(sqlId)
            || !skillIds.ToHashSet().SetEquals(catalog.Select(skill => skill.Id))
            || !expectedNames.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(catalog.Select(skill => skill.Name)))
        {
            throw new InvalidOperationException("Expected three unique catalog skills and three links, including the original SQL row.");
        }
    }
}
