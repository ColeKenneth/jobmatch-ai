using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace JobMatchAI.Infrastructure.Data;

public static class VacancyDetailsSchema
{
    public static async Task EnsureColumnsAsync(AppDbContext db)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite") return;

        await using var transaction = await db.Database.BeginTransactionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "PRAGMA table_info(job_postings)";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                existing.Add(reader.GetString(1));

        string[] columns = ["salary_period", "benefits", "health_insurance",
            "life_insurance", "curriculum_eligibility", "curriculum_notes"];
        foreach (var column in columns.Where(column => !existing.Contains(column)))
        {
            command.CommandText = $"ALTER TABLE job_postings ADD COLUMN {column} TEXT NULL";
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }
}
