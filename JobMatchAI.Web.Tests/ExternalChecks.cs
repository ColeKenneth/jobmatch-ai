using System.Net;
using System.Text.Json;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

static class ExternalChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        check(ExternalJobs.SafeUrl("https://remotive.com/remote-jobs/software-dev/role-1"), "External source accepts only canonical HTTPS listing links");
        foreach (var url in new[] { "javascript:alert(1)", "https://remotive.com.evil.test/remote-jobs/x", "https://127.0.0.1/remote-jobs/x", "https://user@remotive.com/remote-jobs/x", "http://remotive.com/remote-jobs/x", "https://remotive.com:8443/remote-jobs/x" })
            check(!ExternalJobs.SafeUrl(url), "External source rejects unsafe link: " + url);
        using var json = JsonDocument.Parse(ExternalFixtureHandler.Body);
        var parsed = ExternalJobs.Parse(json.RootElement);
        check(parsed.Count == 3 && parsed[0].Company == "Source Company", "External feed maps employer and listing identity from source payload");
        check(parsed[0].Type == "FullTime" && parsed[1].Type == "PartTime", "Employment type is taken from actual source fields");
        using var malformed = JsonDocument.Parse("{\"jobs\":[{\"id\":\"bad\"}]}");
        check(ExternalJobs.Parse(malformed.RootElement).Count == 0, "Malformed source IDs are rejected without inventing listings");
        using var array = JsonDocument.Parse("[]");
        check(ExternalJobs.Parse(array.RootElement).Count == 0, "Unexpected JSON root fails safely");
        var directory = Path.Combine(Path.GetTempPath(), "jobmatch-external-" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Data:Directory"] = directory }).Build();
            var environment = new ExternalEnvironment();
            var handler = new ExternalFixtureHandler();
            var clients = new ExternalClients(handler);
            var feed = new ExternalJobs(clients, config, environment);
            var first = await feed.Get(); var second = await feed.Get();
            check(first.Jobs.Count == 3 && second.Jobs.Count == 3 && handler.Calls == 1, "Feed cache avoids repeated provider requests");
            var restarted = new ExternalJobs(clients, config, environment);
            check((await restarted.Get()).Jobs.Count == 3 && handler.Calls == 1, "Provider cache persists across service restarts");
            var plans = new ExternalApplicationPlans(config, environment); var user = Guid.NewGuid(); var other = Guid.NewGuid();
            var list = await plans.Get(user, first.Jobs);
            check(list.Count == 3 && list.All(p => p.Status == "Planned"), "Automatic application plan does not claim submission or hiring");
            check((await plans.Get(user, first.Jobs)).Count == 3, "Repeated plan display does not create duplicate records");
            await plans.MarkApplied(user, list[0].JobId);
            check((await plans.Get(user, [])).First().Status == "Applied · marked by you", "External applied status is explicitly self-reported");
            check((await plans.Get(other, [])).Count == 0, "Another account cannot read the first account's plan");
            var blocked = false; try { await plans.MarkApplied(other, list[0].JobId); } catch (InvalidOperationException) { blocked = true; }
            check(blocked, "Another account cannot update the first account's plan");
            var noFeedConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Data:Directory"] = Path.Combine(directory, "outage") }).Build();
            var unavailable = await new ExternalJobs(new ExternalClients(new ExternalFixtureHandler { Status = HttpStatusCode.ServiceUnavailable }), noFeedConfig, environment).Get();
            check(unavailable.Error != null && unavailable.Jobs.Count == 0, "Provider outage displays an error instead of fabricated vacancies");
            check(ExternalJobs.Fictional("DEMO VACANCY. Fictional role") && !ExternalJobs.Fictional("Actual employer description"), "Previously seeded fictional vacancies are excluded from live catalog");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}

sealed class ExternalClients(ExternalFixtureHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, false);
}
sealed class ExternalFixtureHandler : HttpMessageHandler
{
    public int Calls;
    public HttpStatusCode Status = HttpStatusCode.OK;
    public const string Body = """
    {"jobs":[
      {"id":1,"url":"https://remotive.com/remote-jobs/software-dev/role-1","title":"Source Role One","company_name":"Source Company","job_type":"full_time","publication_date":"2026-01-01T10:00:00Z","candidate_required_location":"Worldwide","salary":"USD 40000 per year"},
      {"id":2,"url":"https://remotive.com/remote-jobs/customer-support/role-2","title":"Source Role Two","company_name":"Source Company","job_type":"part_time","publication_date":"2026-01-01T10:00:00Z","candidate_required_location":"Asia"},
      {"id":3,"url":"https://remotive.com/remote-jobs/design/role-3","title":"Source Role Three","company_name":"Another Source Company","job_type":"contract","publication_date":"2026-01-01T10:00:00Z","candidate_required_location":"Philippines"}
    ]}
    """;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body, System.Text.Encoding.UTF8, "application/json") });
    }
}
sealed class ExternalEnvironment : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "ExternalChecks";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = Path.GetTempPath();
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = Path.GetTempPath();
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
