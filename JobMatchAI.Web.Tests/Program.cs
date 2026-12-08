using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using JobMatchAI.Application.DTOs;
using Microsoft.Extensions.Configuration;

var passed = 0;
void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS: " + name); passed++; }
IConfiguration Config(string key = "fixture-key", string model = "fixture-model") => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Gemini:ApiKey"] = key, ["Gemini:Model"] = model }).Build();
var handler = new FixtureHandler();
var factory = new FixtureClients(handler);
var service = new GeminiService(factory, Config());
Check(!new GeminiService(factory, Config("", "")).Configured, "Gemini requires a configured key and model");
Check(!new GeminiService(factory, Config("fixture", "../bad/model")).Configured, "Gemini model cannot inject a URL path");
handler.Status = HttpStatusCode.OK; handler.Body = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"A concise reply.\"}]}}]}";
Check(await service.Reply([new ChatTurn("user", "Hello")], default) == "A concise reply.", "Provider text is read correctly");
Check(handler.SawHeader && handler.RequestBody!.Contains("systemInstruction") && handler.RequestBody.Contains("Hello"), "Gemini uses the server-only key header and bounded supplied conversation");
handler.Status = HttpStatusCode.TooManyRequests;
try { await service.Reply([new ChatTurn("user", "Hello")], default); throw new Exception("Expected rejection"); } catch (ChatException e) { Check(e.Code == "quota_exceeded" && !e.Message.Contains("fixture-key"), "Quota failures stay safe and actionable"); }
handler.Status = HttpStatusCode.OK; handler.Body = "{\"candidates\":[]}";
try { await service.Reply([new ChatTurn("user", "Hello")], default); throw new Exception("Expected empty response"); } catch (ChatException e) { Check(e.Code == "empty_reply", "Empty provider replies are not invented"); }
var review = ResumeReview.Extract("Summary\nEntry-level developer\nSkills\nC#\nCertifications\nAzure Fundamentals\nExperience\nInternship\nEducation\nBSIT\nReferences\nNot a credential");
Check(review["Certifications"].SequenceEqual(new[] { "Azure Fundamentals" }) && review["Education"].SequenceEqual(new[] { "BSIT" }) && review["Skills"].SequenceEqual(new[] { "C#" }), "Resume section review uses original lines and stops at unrelated headings");
Check(ResumeReview.Extract("No explicit headings").Values.All(x => x.Count == 0), "Resume review does not fabricate missing sections");
var structuredReview = ResumeReview.Extract("OBJECTIVE\r\nSeeking backend OJT\r\nSKILLS\r\nLanguages: Java, C#, PHP, SQL\r\nFrameworks: ASP.NET Core, Laravel\r\nDatabases: MySQL, PostgreSQL\r\nPROJECTS\r\nCapstone project\r\nEDUCATION: BSIT\r\nREFERENCES: Available upon request");
Check(structuredReview["Professional summary"].SequenceEqual(new[] { "Seeking backend OJT" }) && structuredReview["Skills"].Count == 3 && structuredReview["Skills"][0].Contains("C#") && structuredReview["Experience"].SequenceEqual(new[] { "Capstone project" }) && structuredReview["Education"].SequenceEqual(new[] { "BSIT" }) && structuredReview["Certifications"].Count == 0, "Resume review preserves language skills and distinguishes absent certifications");
var inlineReview = ResumeReview.Extract("Objective: Seeking internship\rSkills: SQL, C#\rCertifications: Azure Fundamentals\rEducation: BSIT");
Check(inlineReview["Skills"].SequenceEqual(new[] { "SQL, C#" }) && inlineReview["Certifications"].SequenceEqual(new[] { "Azure Fundamentals" }) && inlineReview["Professional summary"].SequenceEqual(new[] { "Seeking internship" }), "Resume review supports inline section headings and CR line endings");
var clinicalReview = ResumeReview.Extract("CLINICAL SKILLS\nPatient care\nCLINICAL ROTATIONS\nHospital placement\nAWARDS\nAcademic distinction\nLANGUAGE PROFICIENCY\nFilipino, English");
Check(clinicalReview["Skills"].Contains("Patient care") && clinicalReview["Experience"].Contains("Hospital placement") && clinicalReview["Achievements"].Contains("Academic distinction") && clinicalReview["Languages"].Count == 1, "Resume review recognizes clinical, achievement and language sections across courses");
Check(ResumeReview.CertificationCandidates("Skills\nPatient care\nEducation\nBSN").Count == 0, "Resume without certifications skips optional credential form");
Check(ResumeReview.CertificationCandidates("Certifications: None\nN/A\nNo certifications yet").Count == 0, "Explicit absence does not create credential suggestions");
Check(ResumeReview.CertificationCandidates("Certificate: Basic Life Support\nEducation: BSN").SequenceEqual(new[] { "Basic Life Support" }), "Non-IT credentials are detected for review");
var errors = new List<ValidationResult>();
var register = new RegisterForm { Password = "12345678", ConfirmPassword = "different" };
Check(!Validator.TryValidateObject(register, new ValidationContext(register), errors, true), "Registration rejects incomplete and mismatched credentials");
var student = new StudentDto { StudentIdNumber = "wrong", Program = "BSIT", Gwa = 9 };
Check(!Validator.TryValidateObject(student, new ValidationContext(student), [], true), "Academic profile validates school ID and GWA");
var chosenDate = new DateTime(2026, 11, 20);
Check(DeadlineRules.EndOfPhilippineDayUtc(chosenDate)==new DateTime(2026,11,20,15,59,59,DateTimeKind.Utc).AddTicks(9999999),"Selected Philippine deadline closes at the end of that local day");
Check(DeadlineRules.EndOfPhilippineDayUtc(null)==null,"Optional deadline remains unset");
var visitor = new Microsoft.AspNetCore.Http.DefaultHttpContext();
visitor.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("::ffff:192.168.1.25");
var captured = new HeaderCapture();
using (var forwarded = new HttpClient(new ForwardClientAddress(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = visitor }) { InnerHandler = captured }))
{
    using var spoofed = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:5280/api/Auth/login");
    spoofed.Headers.Add(ForwardClientAddress.Header, "203.0.113.99");
    await forwarded.SendAsync(spoofed);
}
Check(captured.ForwardedFor == "192.168.1.25", "API calls carry the visitor's own address, replacing any supplied value, so sign-in limits apply per visitor");
Check(JobMatchAI.Web.Services.ResumeReview.NameCandidate("Full name: Maria Santos\nSKILLS\nFirst Aid") == "Maria Santos", "Resume name candidate recognizes explicit name");
Check(JobMatchAI.Web.Services.ResumeReview.NameCandidate("CURRICULUM VITAE\nSKILLS") == null, "Resume heading is not treated as a name");
Check(!JobMatchAI.Web.Services.ResumeReview.NameDiffers("MARIA A. SANTOS", "Maria A Santos"), "Name comparison ignores case and punctuation differences");
Check(JobMatchAI.Web.Services.ResumeReview.NameDiffers("Maria Santos", "Juan Cruz"), "Different resume name requires identity review");
await ExternalChecks.Run(Check);
await PrivateResumeChecks.Run(Check);
await IntegrationChecks.Run(Check);
Console.WriteLine($"{passed} checks passed. No live API or Gemini calls were made.");
sealed class FixtureClients(FixtureHandler handler) : IHttpClientFactory { public HttpClient CreateClient(string name) => new(handler, false); }
sealed class HeaderCapture : HttpMessageHandler
{
    public string? ForwardedFor;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ForwardedFor = request.Headers.TryGetValues(ForwardClientAddress.Header, out var values) ? string.Join(",", values) : null;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
sealed class FixtureHandler : HttpMessageHandler
{
    public HttpStatusCode Status = HttpStatusCode.OK;
    public string Body = "{}";
    public bool SawHeader;
    public string? RequestBody;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    { SawHeader = request.Headers.Contains("x-goog-api-key") && !request.RequestUri!.Query.Contains("key"); RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken); return new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") }; }
}
