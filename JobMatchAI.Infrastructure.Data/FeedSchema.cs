using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Infrastructure.Data;

/// <summary>
/// Adds the news-feed tables to databases created before the feed existed. EnsureCreated never alters an
/// existing database, so this takes EF's own create script, keeps the feed tables and indexes, and runs them
/// with IF NOT EXISTS. The SQL therefore always matches the model.
/// </summary>
public static class FeedSchema
{
    /// <summary>Tables added after the first release: the news feed and the registrar's academic records.</summary>
    private static readonly string[] Tables = ["feed_posts", "feed_reactions", "feed_comments", "feed_reports", "company_follows", "academic_records"];

    public static async Task EnsureTablesAsync(AppDbContext db)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite") return;

        var statements = db.Database.GenerateCreateScript()
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(sql => Tables.Any(table => sql.StartsWith($"CREATE TABLE \"{table}\"", StringComparison.Ordinal)
                || (sql.StartsWith("CREATE ", StringComparison.Ordinal) && sql.Contains("INDEX", StringComparison.Ordinal) && sql.Contains($" ON \"{table}\"", StringComparison.Ordinal))))
            .Select(sql => sql
                .Replace("CREATE TABLE \"", "CREATE TABLE IF NOT EXISTS \"", StringComparison.Ordinal)
                .Replace("CREATE UNIQUE INDEX \"", "CREATE UNIQUE INDEX IF NOT EXISTS \"", StringComparison.Ordinal)
                .Replace("CREATE INDEX \"", "CREATE INDEX IF NOT EXISTS \"", StringComparison.Ordinal))
            .ToList();

        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (var sql in statements)
            await db.Database.ExecuteSqlRawAsync(sql);
        await transaction.CommitAsync();
    }
}
