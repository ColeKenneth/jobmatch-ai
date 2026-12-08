using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JobMatchAI.Web.Services;

public record ExternalJob(long Id, string Title, string Company, string Location, string Type, string Salary, DateTimeOffset Published, string Url);
public record ExternalCatalog(DateTimeOffset CheckedAt, List<ExternalJob> Jobs, string? Error);

public sealed class ExternalJobs(IHttpClientFactory clients, IConfiguration config, IWebHostEnvironment environment)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private ExternalCatalog? memory;
    private string CachePath => Path.Combine(config["Data:Directory"] ?? Path.Combine(Directory.GetParent(environment.ContentRootPath)!.FullName, "Data"), "external-jobs", "remotive.json");
    public static bool SafeUrl(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host.Equals("remotive.com", StringComparison.OrdinalIgnoreCase) && uri.Port == 443 && uri.UserInfo.Length == 0 && uri.AbsolutePath.StartsWith("/remote-jobs/", StringComparison.Ordinal);
    public static bool Fictional(string? description) => description?.StartsWith("DEMO VACANCY.", StringComparison.Ordinal) == true || description?.StartsWith("SAMPLE VACANCY.", StringComparison.Ordinal) == true;
    private static string Text(JsonElement item, string key, int max = 250)
    {
        var value = item.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? WebUtility.HtmlDecode(field.GetString() ?? "").Trim() : "";
        value = Regex.Replace(value, "<[^>]*>", "", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        return value.Length > max ? value[..max] : value;
    }
    public static List<ExternalJob> Parse(JsonElement root)
    {
        var jobs = new List<ExternalJob>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("jobs", out var list) || list.ValueKind != JsonValueKind.Array) return jobs;
        foreach (var item in list.EnumerateArray().Take(100))
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var number) || number <= 0) continue;
            var url = Text(item, "url", 1000); var title = Text(item, "title"); var company = Text(item, "company_name");
            if (!SafeUrl(url) || title.Length == 0 || company.Length == 0 || !DateTimeOffset.TryParse(Text(item, "publication_date"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var date) || date > DateTimeOffset.UtcNow.AddMinutes(5)) continue;
            var type = Text(item, "job_type") switch { "full_time" => "FullTime", "part_time" => "PartTime", "internship" => "Internship", "contract" => "Contract", "freelance" => "Freelance", _ => "Not specified" };
            jobs.Add(new ExternalJob(number, title, company, Text(item, "candidate_required_location"), type, Text(item, "salary"), date, url));
        }
        return jobs.DistinctBy(j => j.Id).ToList();
    }
    public async Task<ExternalCatalog> Get(CancellationToken cancellation = default)
    {
        if (config["ExternalJobs:Enabled"] == "false") return new ExternalCatalog(DateTimeOffset.UtcNow, [], null);
        await Gate.WaitAsync(cancellation);
        try
        {
            if (memory == null && File.Exists(CachePath) && new FileInfo(CachePath).Length < 1024 * 1024)
            {
                try { memory = JsonSerializer.Deserialize<ExternalCatalog>(await File.ReadAllTextAsync(CachePath, cancellation)); }
                catch (Exception error) when (error is IOException or JsonException) { }
            }
            if (memory?.Jobs != null && memory.CheckedAt <= DateTimeOffset.UtcNow && DateTimeOffset.UtcNow - memory.CheckedAt < TimeSpan.FromHours(6))
                return memory with { Jobs = memory.Jobs.Where(j => SafeUrl(j.Url)).ToList() };
            try
            {
                using var response = await clients.CreateClient("Remotive").GetAsync("https://remotive.com/api/remote-jobs?limit=100", cancellation);
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
                var jobs = Parse(json.RootElement);
                memory = new ExternalCatalog(DateTimeOffset.UtcNow, jobs, jobs.Count == 0 ? "No listings were returned by the source. Open Remotive to check current openings." : null);
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException)
            {
                memory = new ExternalCatalog(DateTimeOffset.UtcNow, [], "The job source could not be reached. Open Remotive to check vacancies directly.");
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                var temp = CachePath + ".tmp";
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(memory), cancellation);
                File.Move(temp, CachePath, true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return memory;
        }
        finally { Gate.Release(); }
    }
}

public record ApplicationPlan(long JobId, string Title, string Company, string Location, string Url, string Status, DateTimeOffset CreatedAt);
public sealed class ExternalApplicationPlans(IConfiguration config, IWebHostEnvironment environment)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private string FilePath(Guid user) => user == Guid.Empty ? throw new InvalidOperationException("Sign in first.") : Path.Combine(config["Data:Directory"] ?? Path.Combine(Directory.GetParent(environment.ContentRootPath)!.FullName, "Data"), "application-plans", user.ToString("N") + ".json");
    public async Task<List<ApplicationPlan>> Get(Guid user, IEnumerable<ExternalJob> suggestions)
    {
        await Gate.WaitAsync();
        try
        {
            var path = FilePath(user);
            List<ApplicationPlan> plans = [];
            if (File.Exists(path))
            {
                if (new FileInfo(path).Length > 1024 * 1024) return [];
                try { plans = JsonSerializer.Deserialize<List<ApplicationPlan>>(await File.ReadAllTextAsync(path)) ?? []; }
                catch (Exception error) when (error is IOException or JsonException) { return []; }
            }
            else
            {
                plans = suggestions.Take(3).Where(j => ExternalJobs.SafeUrl(j.Url)).Select(j => new ApplicationPlan(j.Id, j.Title, j.Company, j.Location, j.Url, "Planned", DateTimeOffset.UtcNow)).ToList();
                if (plans.Count > 0) await Save(path, plans);
            }
            return plans.Where(p => ExternalJobs.SafeUrl(p.Url) && p.Status is "Planned" or "Applied · marked by you").ToList();
        }
        finally { Gate.Release(); }
    }
    private static async Task Save(string path, List<ApplicationPlan> plans)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(plans));
        File.Move(temp, path, true);
    }
    public async Task MarkApplied(Guid user, long id)
    {
        await Gate.WaitAsync();
        try
        {
            var path = FilePath(user);
            if (!File.Exists(path)) throw new InvalidOperationException("This opportunity is not in your plan.");
            var plans = JsonSerializer.Deserialize<List<ApplicationPlan>>(await File.ReadAllTextAsync(path)) ?? [];
            var index = plans.FindIndex(p => p.JobId == id && ExternalJobs.SafeUrl(p.Url));
            if (index < 0) throw new InvalidOperationException("This opportunity is not in your plan.");
            plans[index] = plans[index] with { Status = "Applied · marked by you" };
            await Save(path, plans);
        }
        finally { Gate.Release(); }
    }
}
