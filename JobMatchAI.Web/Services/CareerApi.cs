using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using JobMatchAI.Application.DTOs;
using Microsoft.AspNetCore.Authentication;

namespace JobMatchAI.Web.Services;

public sealed class CareerApi(IHttpClientFactory clients, IHttpContextAccessor context)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public Guid UserId => Guid.TryParse(context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    public async Task<T?> Get<T>(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await Send(request);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return default;
        await Ensure(response);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json);
        }
        catch (JsonException) { throw new CareerException("The career service returned an unexpected response. Please try again later."); }
    }
    public async Task<T?> Save<T>(HttpMethod method, string path, object body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        using var response = await Send(request);
        await Ensure(response);
        try
        {
            return response.StatusCode == HttpStatusCode.NoContent ? default : await response.Content.ReadFromJsonAsync<T>(Json);
        }
        catch (JsonException) { throw new CareerException("The career service returned an unexpected response. Refresh before retrying a write."); }
    }
    public async Task Delete(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        using var response = await Send(request);
        await Ensure(response);
    }
    public Task<StudentDto?> OwnStudent() => Get<StudentDto>($"api/Students/user/{UserId}");
    public Task<JobMatchAI.Web.Models.EmployerStatus?> EmployerReviewStatus() => Get<JobMatchAI.Web.Models.EmployerStatus>("api/workflow/employer/status");
    /// <summary>The signed-in candidate's ranked matches, or null when they have no profile yet.</summary>
    public Task<List<RankedMatch>?> RankedMatches() => Get<List<RankedMatch>>("api/Match/ranked");
    public async Task<List<SkillDto>> SkillCatalog() => await Get<List<SkillDto>>("api/Skills") ?? [];
    public async Task<List<JobSkillDto>> JobSkills(Guid jobId) => await Get<List<JobSkillDto>>($"api/JobSkills/job/{jobId}") ?? [];

    /// <summary>Makes the vacancy's required skills exactly <paramref name="desired"/>.</summary>
    public async Task SyncRequiredSkills(Guid jobId, IReadOnlyCollection<Guid> desired)
    {
        var current = await JobSkills(jobId);
        foreach (var link in current.Where(link => !desired.Contains(link.SkillId)))
            await Delete($"api/JobSkills/{link.Id}");
        foreach (var link in current.Where(link => desired.Contains(link.SkillId) && !link.IsRequired))
            await Save<object>(HttpMethod.Put, $"api/JobSkills/{link.Id}", link with { IsRequired = true });
        foreach (var skillId in desired.Where(id => current.All(link => link.SkillId != id)))
            await Save<JobSkillDto>(HttpMethod.Post, $"api/JobSkills/job/{jobId}", new JobSkillDto { JobPostingId = jobId, SkillId = skillId, IsRequired = true });
    }
    public async Task<string> ReviewResume(IFormFile file)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StreamContent(file.OpenReadStream()), "file", Path.GetFileName(file.FileName));
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/Resume/review") { Content = body };
        using var response = await Send(request);
        await Ensure(response);
        ResumeReviewResult? data;
        try { data = await response.Content.ReadFromJsonAsync<ResumeReviewResult>(Json); }
        catch (JsonException) { throw new CareerException("The career service returned an invalid resume review response."); }
        if (string.IsNullOrWhiteSpace(data?.Text) || data.Text.Length > 100000)
            throw new CareerException("No readable resume text was returned.");
        return data.Text;
    }
    private sealed record ResumeReviewResult(string Text);
    public async Task ImportSavedResume(PrivateResumeStore archive, Guid? studentId)
    {
        var saved = archive.Get(UserId) ?? throw new CareerException("No private original resume is available. Upload it again.");
        using var stream = new MemoryStream(saved.Bytes, writable: false);
        var file = new FormFile(stream, 0, stream.Length, "file", saved.Name);
        if (studentId.HasValue) await Upload(studentId.Value, file); else await UploadAlumni(file);
    }
    public async Task<string> ReviewSavedResume(PrivateResumeStore archive)
    {
        var saved = archive.Get(UserId) ?? throw new CareerException("No private original resume is available. Upload it again.");
        using var stream = new MemoryStream(saved.Bytes, writable: false);
        return await ReviewResume(new FormFile(stream, 0, stream.Length, "file", saved.Name));
    }
    public async Task Upload(Guid studentId, IFormFile file, bool useAi = false, bool shareNewSkills = false)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StreamContent(file.OpenReadStream()), "file", Path.GetFileName(file.FileName));
        body.Add(new StringContent(useAi ? "true" : "false"), "useAi");
        body.Add(new StringContent(shareNewSkills ? "true" : "false"), "shareNewSkills");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/Students/{studentId}/upload-resume") { Content = body };
        using var response = await Send(request);
        await Ensure(response);
    }
    public async Task UploadAlumni(IFormFile file, bool useAi = false)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StreamContent(file.OpenReadStream()), "file", Path.GetFileName(file.FileName));
        body.Add(new StringContent(useAi ? "true" : "false"), "useAi");
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/workflow/alumni/resume") { Content = body };
        using var response = await Send(request);
        await Ensure(response);
    }
    /// <summary>Uploads the registrar's roster CSV and returns the import result.</summary>
    public async Task<RosterImportResult?> UploadRoster(IFormFile file)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StreamContent(file.OpenReadStream()), "file", Path.GetFileName(file.FileName));
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/academic-records/import") { Content = body };
        using var response = await Send(request);
        await Ensure(response);
        return await response.Content.ReadFromJsonAsync<RosterImportResult>();
    }
    /// <summary>"Verified" or "Not verified" for the signed-in student or alumnus.</summary>
    public async Task<string> OwnAcademicStatus() =>
        (await Get<AcademicStatusModel>("api/academic-records/me"))?.Status ?? "Not verified";
    private async Task<HttpResponseMessage> Send(HttpRequestMessage request)
    {
        var http = context.HttpContext!;
        var token = await http.GetTokenAsync("access_token");
        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            return await clients.CreateClient("CareerApi").SendAsync(request, http.RequestAborted);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new CareerException("The career service is unavailable. Please check that the C# API is running and try again.");
        }
    }
    private static async Task Ensure(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
        {
            try
            {
                using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("message", out var detail)
                    && detail.ValueKind == JsonValueKind.String && detail.GetString() is string message && message.Length is > 0 and <= 500)
                    throw new CareerException(message);
            }
            catch (JsonException) { /* Fall back to the stable user-facing message. */ }
        }
        throw new CareerException(response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Your session has expired. Please sign in again.",
            HttpStatusCode.Forbidden => "Your account does not have access to this information.",
            HttpStatusCode.BadRequest => "Please check the information and file requirements before trying again.",
            HttpStatusCode.Conflict => "This action conflicts with the current record. Refresh and check for an existing application, a completed status, or employer verification before retrying.",
            HttpStatusCode.TooManyRequests => "You have sent several requests. Wait a moment before trying again.",
            _ => "The career service could not complete this request. Please try again."
        });
    }
}
public sealed class CareerException(string message) : Exception(message);
