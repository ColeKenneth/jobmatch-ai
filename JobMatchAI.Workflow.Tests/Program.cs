using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JobMatchAI.Infrastructure.Data;
using JobMatchAI.Application.Authentication.Interfaces;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Domain.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using JobMatchAI.Security;
using Microsoft.Extensions.DependencyInjection.Extensions;

await SkillNormalizationTest.RunAsync();
if (args is ["--skill-normalization"]) return;

var count = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception(label); Console.WriteLine("PASS: " + label); count++; }
var nursingSkills = JobMatchAI.Application.Services.Implementations.ResumeSkillDiscovery.Discover("SKILLS\r\nPatient Care, Vital Signs Monitoring\r\nClinical: Infection Control; First Aid\r\nEDUCATION\r\nBS Nursing\r\nREFERENCES\r\nPrivate Name", Array.Empty<string>(), new[] { "Patient Care", "Invented Skill" });
Check(nursingSkills.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(new[] { "Patient Care", "Vital Signs Monitoring", "Infection Control", "First Aid" }), "Resume skill discovery supports healthcare and rejects unsupported AI claims");
var hospitalitySkills = JobMatchAI.Application.Services.Implementations.ResumeSkillDiscovery.Discover("Professional skills: Guest Relations, Food Safety\nEXPERIENCE\nHotel placement", Array.Empty<string>());
Check(hospitalitySkills.Length == 2 && hospitalitySkills.Contains("Guest Relations"), "Resume discovery works for hospitality outside IT");
Check(JobMatchAI.Application.Services.Implementations.ResumeSkillDiscovery.MissingProgram("Education: BS Nursing") == "BSN" && JobMatchAI.Application.Services.Implementations.ResumeSkillDiscovery.MissingProgram("BS Nursing and BSIT") == null, "Only unambiguous resume program suggestions are used");
var temp = Path.Combine(Path.GetTempPath(), "jobmatch-tests-" + Guid.NewGuid());
var priorDataDirectory = Environment.GetEnvironmentVariable("Data__Directory");
Environment.SetEnvironmentVariable("Data__Directory", temp);
try
{
    await using var factory = new WebApplicationFactory<ApiAssemblyMarker>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Development");
        b.ConfigureServices(services => { services.RemoveAll<IRegistrationMail>(); services.AddSingleton<IRegistrationMail, FixtureMail>(); });
        b.UseContentRoot(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../JobMatchAI")));
        b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Data:Directory"] = temp, ["Jwt:Key"] = new string('x', 64) }));
    });
    var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });
    async Task<(HttpStatusCode Status, JsonElement Json)> Call(HttpClient client, string path, object? body = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? (body == null ? HttpMethod.Get : HttpMethod.Post), path);
        if (body != null)
            request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if ((int)response.StatusCode >= 500)
            Console.WriteLine("SERVER RESPONSE " + text);
        JsonElement data = default;
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                data = JsonSerializer.Deserialize<JsonElement>(text);
            }
            catch (JsonException) { }
        }
        return (response.StatusCode, data);
    }
    async Task<HttpClient> Account(string name, int role)
    {
        var verification = await Call(anonymous, "/api/Auth/registration-code", new { email = name + "@example.test", privacyAccepted = true });
        Check(verification.Status == HttpStatusCode.OK, "Registration sends a private email code: " + name);
        var auth = await Call(anonymous, "/api/Auth/register", new
        {
            privacyAccepted = true,
            verificationId = verification.Json.GetProperty("verificationId").GetString(),
            verificationCode = FixtureMail.Codes[name + "@example.test"],
            firstName = name,
            lastName = "Fixture",
            email = name + "@example.test",
            password = "FixtureOnlyPass123!",
            role
        });
        Check(auth.Status == HttpStatusCode.OK, "Register actual " + name + " account");
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.Json.GetProperty("token").GetString());
        return client;
    }
    async Task<HttpClient> Staff(string name, UserRole role)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            db.Users.Add(new User { FirstName = name, LastName = "Fixture", Email = name + "@example.test", Role = role, PasswordHash = hash.Hash("FixtureOnlyPass123!") });
            await db.SaveChangesAsync();
        }
        var auth = await Call(anonymous, "/api/Auth/login", new
        {
            email = name + "@example.test",
            password = "FixtureOnlyPass123!"
        });
        Check(auth.Status == HttpStatusCode.OK, "Staff uses real password authentication: " + name);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.Json.GetProperty("token").GetString());
        return client;
    }
    var verifyService = factory.Services.GetRequiredService<RegistrationVerification>();
    FixtureMail.Fail=true;
    var failedDelivery=await Call(anonymous,"/api/Auth/registration-code",new { email="delivery@example.test",privacyAccepted=true });FixtureMail.Fail=false;
    Check(failedDelivery.Status==HttpStatusCode.ServiceUnavailable && !failedDelivery.Json.TryGetProperty("verificationId",out _),"Failed mail delivery never reports successful verification delivery");
    var cooldown = await Call(anonymous, "/api/Auth/registration-code", new { email = "delivery@example.test", privacyAccepted = true });
    Check(cooldown.Status == HttpStatusCode.TooManyRequests && cooldown.Json.GetProperty("code").GetString() == "retry_later",
        "Resend cooldown returns a distinct rate-limit response");
    bool unconfiguredBlocked=false;try{await new RegistrationMail(new ConfigurationBuilder().Build()).Send("unused@example.test","123456");}catch(InvalidOperationException){unconfiguredBlocked=true;}
    Check(unconfiguredBlocked,"Missing SMTP configuration fails closed without fake codes");

    Check((await Call(anonymous, "/api/Auth/registration-code", new { email="privacy@example.test", privacyAccepted=false })).Status==HttpStatusCode.BadRequest,"Code delivery requires privacy acknowledgement");
    var missingProof=await Call(anonymous,"/api/Auth/register",new { firstName="NoProof",lastName="Fixture",email="proof@example.test",password="FixtureOnlyPass123!",role=1,privacyAccepted=true });
    Check(missingProof.Status==HttpStatusCode.BadRequest,"Direct API registration cannot bypass email proof");
    var challenge=await verifyService.Issue("check@example.test"); var secret=FixtureMail.Codes["check@example.test"];
    Check(!await verifyService.Consume("another@example.test",challenge,secret),"Email codes are bound to the requested address");
    Check(await verifyService.Consume("check@example.test",challenge,secret),"Valid emailed code can be consumed");
    Check(!await verifyService.Consume("check@example.test",challenge,secret),"Verification code replay is rejected");
    bool throttled=false;try{await verifyService.Issue("check@example.test");}catch(InvalidOperationException){throttled=true;}
    Check(throttled,"Resend cooldown survives a completed verification");
    // Regression: a successful resend must invalidate an earlier OTP for either purpose.
    foreach (var purpose in new string?[] { null, RegistrationVerification.ResetPurpose })
    {
        var address = purpose is null ? "resend-reg@example.test" : "resend-reset@example.test";
        var mailbox = purpose is null ? FixtureMail.Codes : FixtureMail.ResetCodes;
        var label = purpose is null ? "Registration" : "Password reset";
        var oldId = await verifyService.Issue(address, purpose);
        var oldCode = mailbox[address];
        // Advance only the fixture issue timestamp to avoid waiting through the cooldown.
        await using (var resendDb = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(temp, "registration.db")))
        {
            await resendDb.OpenAsync();
            using var advance = resendDb.CreateCommand();
            advance.CommandText = "UPDATE RegistrationCodes SET Issued=Issued-61 WHERE Id=$id";
            advance.Parameters.AddWithValue("$id", oldId);
            await advance.ExecuteNonQueryAsync();
        }
        var newId = await verifyService.Issue(address, purpose);
        var newCode = mailbox[address];
        Check(oldId != newId && oldCode != newCode, label + " resend issues a distinct challenge and code");
        Check(!await verifyService.Consume(address, oldId, oldCode, purpose), label + " rejects superseded challenge and code");
        Check(!await verifyService.Consume(address, newId, oldCode, purpose), label + " rejects old code with new challenge");
        Check(await verifyService.Consume(address, newId, newCode, purpose), label + " accepts latest code");
        Check(!await verifyService.Consume(address, newId, newCode, purpose), label + " rejects replay of latest code");
    }
    var limited=await verifyService.Issue("limited@example.test");var correct=FixtureMail.Codes["limited@example.test"];var wrong=correct=="000000"?"999999":"000000";
    for(int n=0;n<5;n++)await verifyService.Consume("limited@example.test",limited,wrong);
    Check(!await verifyService.Consume("limited@example.test",limited,correct),"Five failed guesses lock the code");
    var expiredChallenge=await verifyService.Issue("expired@example.test");
    await using(var verificationDb=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+Path.Combine(temp,"registration.db")))
    {
        await verificationDb.OpenAsync();using var expire=verificationDb.CreateCommand();expire.CommandText="UPDATE RegistrationCodes SET Expires=0 WHERE Id=$id";expire.Parameters.AddWithValue("$id",expiredChallenge);await expire.ExecuteNonQueryAsync();
        using var hashed=verificationDb.CreateCommand();hashed.CommandText="SELECT Hash FROM RegistrationCodes WHERE Id=$id";hashed.Parameters.AddWithValue("$id",expiredChallenge);var value=(byte[])(await hashed.ExecuteScalarAsync())!;
        Check(!System.Text.Encoding.UTF8.GetString(value).Contains(FixtureMail.Codes["expired@example.test"]),"Verification database never stores plaintext codes");
    }
    Check(!await verifyService.Consume("expired@example.test",expiredChallenge,FixtureMail.Codes["expired@example.test"]),"Expired email codes cannot register an account");
    Check((await Call(anonymous, "/health")).Status == HttpStatusCode.OK, "Bundled API starts with persistent SQLite");
    Check((await Call(anonymous, "/api/workflow/staff")).Status == HttpStatusCode.Unauthorized, "Anonymous staff access denied");
    Check((await Call(anonymous, "/api/Auth/register", new
    {
        firstName = "Attack",
        lastName = "Fixture",
        email = "attack@example.test",
        password = "FixtureOnlyPass123!",
        role = 4
    })).Status == HttpStatusCode.BadRequest, "Direct API registration cannot request Admin");
    var admin = await Staff("admin", UserRole.Admin);
    var officer = await Staff("officer", UserRole.PlacementOfficer);
    var student = await Account("student", 1);
    var duplicateCode = await Call(anonymous, "/api/Auth/registration-code", new { email = "STUDENT@example.test", privacyAccepted = true });
    Check(duplicateCode.Status == HttpStatusCode.Conflict, "Existing email cannot request registration OTP with different casing");
    var duplicateRegistration = await Call(anonymous, "/api/Auth/register", new { email = "STUDENT@example.test", firstName = "Duplicate", lastName = "Fixture", password = "FixtureOnlyPass123!", role = 3, privacyAccepted = true, verificationId = new string('a', 32), verificationCode = "123456" });
    Check(duplicateRegistration.Status == HttpStatusCode.Conflict, "Existing email cannot create a second account under another role");
    var other = await Account("other", 1);
    var alumni = await Account("alumni", 2);
    var employer = await Account("employer", 3);
    var otherEmployer = await Account("otheremployer", 3);
    var studentMe = (await Call(student, "/api/Users/me")).Json;
    var studentId = studentMe.GetProperty("id").GetGuid();
    var alumniId = (await Call(alumni, "/api/Users/me")).Json.GetProperty("id").GetGuid();
    var employerId = (await Call(employer, "/api/Users/me")).Json.GetProperty("id").GetGuid();
    Check((await Call(student, "/api/workflow/staff")).Status == HttpStatusCode.Forbidden, "Student cannot access staff workflow");
    Check((await Call(officer, "/api/Users")).Status == HttpStatusCode.Forbidden, "Placement Officer cannot access admin account directory");
    var changed = await Call(student, "/api/Users/me", new
    {
        firstName = "Student",
        lastName = "Fixture",
        email = "student@example.test",
        role = 4,
        isActive = false
    }, HttpMethod.Put);
    Check(changed.Status == HttpStatusCode.NoContent, "Own basic-account update succeeds");
    var safe = (await Call(student, "/api/Users/me")).Json;
    Check(safe.GetProperty("role").GetInt32() == 1 && safe.GetProperty("isActive").GetBoolean(), "Own-account updates cannot elevate role or change active flag");
    var profile = await Call(student, "/api/Students", new
    {
        userId = studentId,
        studentIdNumber = "26-QC20211",
        program = "BSIT",
        yearLevel = 1,
        gwa = 1.75
    });
    Check(profile.Status == HttpStatusCode.Created, "Real student profile stored");
    var sid = profile.Json.GetProperty("id").GetGuid();
    Check((await Call(other, "/api/Students/" + sid)).Status == HttpStatusCode.Forbidden, "Another candidate cannot read private student record");
    Check((await Call(other, "/api/Students/" + sid, new
    {
        userId = studentId,
        studentIdNumber = "26-QC20211",
        program = "Changed",
        yearLevel = 1,
        gwa = 1.5
    }, HttpMethod.Put)).Status == HttpStatusCode.Forbidden, "Another candidate cannot overwrite student profile");

    // Registrar roster: academic details come from official records; IDs can't be borrowed.
    async Task<(HttpStatusCode Status, JsonElement Json)> UploadRoster(HttpClient client, string csv)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)), "file", "roster.csv");
        using var response = await client.PostAsync("/api/academic-records/import", body);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, string.IsNullOrWhiteSpace(text) ? default : JsonSerializer.Deserialize<JsonElement>(text));
    }
    var rosterCsv = "Student ID,First name,Last name,Program,Year level,Graduation date,GWA,Status\n"
        + "22-QC10001,Rostered,Fixture,BS Hospitality Management,Graduating,2026-06-15,1.50,Enrolled\n"
        + "22-QC10002,\"Someone, Jr\",Elsewhere,BSIT,Graduating,2026-06-15,2.00,Enrolled\n"
        + "99-XX,Bad,Row,BSIT,Graduating,2026-06-15,1.00,Enrolled\n"
        + "18-QC10003,Graduate,Fixture,BSA,,2022-05-30,,Graduated\n";
    Check((await UploadRoster(student, rosterCsv)).Status == HttpStatusCode.Forbidden, "Students cannot upload the registrar roster");
    Check((await Call(employer, "/api/academic-records/summary")).Status == HttpStatusCode.Forbidden, "Employers cannot read the registrar roster summary");
    var import = await UploadRoster(officer, rosterCsv);
    Check(import.Status == HttpStatusCode.OK && import.Json.GetProperty("added").GetInt32() == 3 && import.Json.GetProperty("skipped").GetInt32() == 1
        && import.Json.GetProperty("errors")[0].GetString()!.Contains("Line 4"), "Roster import adds valid rows and reports the invalid line");
    var rostered = await Account("rostered", 1);
    var rosteredId = (await Call(rostered, "/api/Users/me")).Json.GetProperty("id").GetGuid();
    var claimed = await Call(rostered, "/api/Students", new { userId = rosteredId, studentIdNumber = " 22-qc10001 ", program = "BSIT", yearLevel = 1, gwa = 1.0 });
    Check(claimed.Status == HttpStatusCode.Created && claimed.Json.GetProperty("program").GetString() == "BSHM" && claimed.Json.GetProperty("gwa").GetDecimal() == 1.50m
        && claimed.Json.GetProperty("graduationDate").GetString() == "2026-06-15", "A lower-case Student ID with spaces is accepted, and registrar values replace typed program, GWA and graduation date");
    Check(claimed.Json.GetProperty("studentIdNumber").GetString() == "22-QC10001", "Student IDs are stored trimmed and upper case");
    Check((await Call(rostered, "/api/academic-records/me")).Json.GetProperty("status").GetString() == "Verified", "A student matching the roster is verified");
    Check((await Call(rostered, "/api/Students/" + claimed.Json.GetProperty("id").GetGuid(), new { userId = rosteredId, studentIdNumber = "22-QC10001", program = "BSIT", yearLevel = 1, gwa = 1.0 }, HttpMethod.Put)).Status == HttpStatusCode.NoContent
        && (await Call(rostered, "/api/Students/" + claimed.Json.GetProperty("id").GetGuid())).Json.GetProperty("gwa").GetDecimal() == 1.50m, "Verified academic fields can't be changed by the student");
    var borrowed = await Call(other, "/api/Students", new { userId = (await Call(other, "/api/Users/me")).Json.GetProperty("id").GetGuid(), studentIdNumber = "22-QC10002", program = "BSIT", yearLevel = 1, gwa = 1.0 });
    Check(borrowed.Status == HttpStatusCode.BadRequest, "A Student ID belonging to someone else in the roster is refused");
    Check((await Call(student, "/api/academic-records/me")).Json.GetProperty("status").GetString() == "Not verified", "A Student ID not in the roster is allowed but not verified");
    Check((await Call(rostered, "/api/workflow/candidates/" + rosteredId + "/profile")).Json.GetProperty("academicStatus").GetString() == "Verified", "The candidate profile carries the verification status");
    var summary = (await Call(officer, "/api/academic-records/summary")).Json;
    Check(summary.GetProperty("records").GetInt32() == 3 && summary.GetProperty("studentsVerified").GetInt32() == 1 && summary.GetProperty("graduates").GetInt32() == 1, "Roster summary counts records and verified students");

    Check((await Call(alumni, "/api/Alumni", new
    {
        userId = alumniId,
        program = "BSIT",
        graduationYear = 2025,
        currentEmployer = "Example",
        currentPosition = "Developer"
    })).Status == HttpStatusCode.Created, "Alumni career profile is persisted");
    var alumniProfileId = (await Call(alumni, "/api/Alumni/user/" + alumniId)).Json.GetProperty("id").GetGuid();
    Check((await Call(alumni, "/api/EmploymentHistories/alumni/" + Guid.NewGuid(), new
    {
        alumniId = alumniProfileId,
        companyName = "Fixture",
        position = "Developer",
        startDate = "2024-01-01",
        isCurrent = true
    })).Status == HttpStatusCode.Forbidden, "Employment-history parent route cannot be replaced by a posted owner ID");
    Check((await Call(alumni,"/api/Alumni/"+alumniProfileId,new {userId=alumniId,program="BSIT",graduationYear=DateTime.UtcNow.AddHours(8).Year},HttpMethod.Put)).Status==HttpStatusCode.NoContent,"The current graduation year in Philippine time is accepted");
    using (var docStream = new MemoryStream())
    {
        using (var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(docStream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document, true))
        {
            var part = doc.AddMainDocumentPart();
            part.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(new DocumentFormat.OpenXml.Wordprocessing.Body(new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Text("Alumni resume with C# and SQL experience.")))));
            part.Document.Save();
        }
        using var upload = new MultipartFormDataContent();
        upload.Add(new ByteArrayContent(docStream.ToArray()), "file", "resume.docx");
        var response = await alumni.PostAsync("/api/workflow/alumni/resume", upload);
        Check(response.StatusCode == HttpStatusCode.NoContent, "Alumni DOCX text extraction uses the real parser");
        Check((await Call(alumni, "/api/workflow/alumni/resume")).Json.GetProperty("resumeText").GetString()!.Contains("C# and SQL"), "Alumni resume text persists privately");
        Check((await Call(employer, "/api/workflow/alumni/resume")).Status == HttpStatusCode.Forbidden, "Employer cannot access private alumni resume route");
    }
    foreach (var path in new[]{
        "/api/StudentSkills/student/"+sid,
        "/api/Certifications/student/"+sid,
        "/api/EmploymentHistories/alumni/"+alumniProfileId,
        "/api/MatchResults/student/"+sid,
        "/api/MatchResults/job/"+Guid.NewGuid(),
        "/api/MatchResults/student/"+sid+"/job/"+Guid.NewGuid(),
        "/api/MatchResults/"+Guid.NewGuid(),
        "/api/Certifications/"+Guid.NewGuid(),
        "/api/StudentSkills/"+Guid.NewGuid(),
        "/api/EmploymentHistories/"+Guid.NewGuid()})
        Check((await Call(anonymous, path)).Status == HttpStatusCode.Unauthorized, "Private candidate route requires sign-in: " + path.Split('/')[2]);
    var company = await Call(employer, "/api/Employers", new
    {
        userId = employerId,
        companyName = "Fixture Company",
        industry = "Technology"
    });
    Check(company.Status == HttpStatusCode.Created, "Employer creates actual company profile");
    var cid = company.Json.GetProperty("id").GetGuid();
    var job = await Call(employer, "/api/JobPostings", new
    {
        employerId = cid,
        title = "C# Developer",
        description = "Build useful software.",
        requirements = "Program: BSIT\nCertifications: Azure Fundamentals",
        minExperienceYears = 2,
        minSalary = 22000,
        maxSalary = 28000,
        salaryPeriod = "Monthly",
        benefits = "Paid leave",
        healthInsurance = "HMO after probation",
        lifeInsurance = "Group life insurance",
        curriculumEligibility = "Both",
        curriculumNotes = "Equivalent IT qualifications accepted.",
        location = "Quezon City",
        employmentType = 1,
        isActive = true,
        postedDate = DateTime.UtcNow
    });
    Check(job.Status == HttpStatusCode.Created, "Employer creates an actual vacancy");
    var jid = job.Json.GetProperty("id").GetGuid();
    Check((await Call(employer, "/api/JobSkills/job/" + Guid.NewGuid(), new
    {
        jobPostingId = jid,
        skillId = Guid.NewGuid(),
        minimumProficiencyLevel = 1,
        priority = 1
    })).Status == HttpStatusCode.Forbidden, "Job-skill parent route cannot be replaced by a posted owned-job ID");
    Check((await Call(anonymous, "/api/JobPostings/active")).Json.GetArrayLength() == 0, "Unverified employer and unapproved vacancy stay unpublished");
    Check((await Call(anonymous, "/api/JobPostings/" + jid)).Status == HttpStatusCode.NotFound, "Direct public vacancy URL respects approval");
    Check((await Call(otherEmployer, "/api/JobPostings/" + jid + "/close", new
    {
    }, HttpMethod.Patch)).Status == HttpStatusCode.Forbidden, "API blocks another employer closing a listing");
    Check((await Call(admin, "/api/workflow/staff/jobs/" + jid + "/approve", new
    {
        resolved = true, reviewed = true
    })).Status == HttpStatusCode.Forbidden, "Admin cannot publish vacancies using the admin account alone");
    Check((await Call(officer, "/api/workflow/staff/employers/" + cid + "/verify",
        new { resolved = true })).Status == HttpStatusCode.BadRequest, "Company verification requires a confirmed identity review");
    Check((await Call(officer, "/api/workflow/staff/employers/" + cid + "/verify", new
    {
        resolved = true, reviewed = true
    })).Status == HttpStatusCode.NoContent, "Placement Officer verifies employer");
    Check((await Call(officer, "/api/workflow/staff/jobs/" + jid + "/approve", new
    {
        resolved = true, reviewed = true
    })).Status == HttpStatusCode.NoContent, "Placement Officer approves vacancy");
    Check((await Call(anonymous, "/api/JobPostings/active")).Json.GetArrayLength() == 1, "Approved job becomes visible to candidates");
    var employerStatus = await Call(employer, "/api/workflow/employer/status");
    Check(employerStatus.Status == HttpStatusCode.OK && employerStatus.Json.GetProperty("verified").GetBoolean()
        && employerStatus.Json.GetProperty("approvedJobIds").EnumerateArray().Any(id => id.GetGuid() == jid),
        "Employer can see its own verification and published vacancies");
    Check((await Call(student, "/api/workflow/employer/status")).Status == HttpStatusCode.Forbidden, "Candidates cannot read employer review status");
    var listingDetails = (await Call(anonymous, "/api/JobPostings/" + jid)).Json;
    Check(listingDetails.GetProperty("minSalary").GetDecimal() == 22000
        && listingDetails.GetProperty("maxSalary").GetDecimal() == 28000
        && listingDetails.GetProperty("salaryPeriod").GetString() == "Monthly"
        && listingDetails.GetProperty("benefits").GetString() == "Paid leave"
        && listingDetails.GetProperty("healthInsurance").GetString() == "HMO after probation"
        && listingDetails.GetProperty("lifeInsurance").GetString() == "Group life insurance"
        && listingDetails.GetProperty("curriculumEligibility").GetString() == "Both"
        && listingDetails.GetProperty("curriculumNotes").GetString() == "Equivalent IT qualifications accepted."
        && listingDetails.GetProperty("minExperienceYears").GetInt32() == 2,
        "Approved vacancy preserves compensation, insurance, curriculum and experience details");
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.MatchResults.Add(new MatchResult { StudentId = sid, JobPostingId = jid, MatchScore = 50, MatchExplanation = "Synthetic ownership test record; not a trained-model output." });
        await db.SaveChangesAsync();
    }
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sql = new Skill { Name = "SQL" };
        var python = new Skill { Name = "Python" };
        db.AddRange(sql, python);
        db.JobSkills.AddRange(new JobSkill { JobPostingId = jid, SkillId = sql.Id },
            new JobSkill { JobPostingId = jid, SkillId = python.Id });
        await db.SaveChangesAsync();
    }
    var jobBoard = await Call(anonymous, "/api/jobboard");
    var boardItem = jobBoard.Json.EnumerateArray().Single();
    Check(jobBoard.Status == HttpStatusCode.OK && boardItem.GetProperty("job").GetProperty("id").GetGuid() == jid
        && boardItem.GetProperty("companyName").GetString()!.Length > 0
        && boardItem.GetProperty("requiredSkills").EnumerateArray().Select(s => s.GetProperty("name").GetString()).SequenceEqual(new[] { "Python", "SQL" }),
        "Public job board lists only the published vacancy, with its company and required skills");
    // ---------- News feed ----------
    var employerPost = await Call(employer, "/api/feed", new { body = "We're hiring a junior developer. Apply below!", jobId = jid });
    Check(employerPost.Status == HttpStatusCode.OK, "Verified employer can post to the feed with its published vacancy attached");
    var officePost = await Call(officer, "/api/feed", new { body = "Job fair on Friday at the WCC gym." });
    Check(officePost.Status == HttpStatusCode.OK, "Placement Office can post announcements");
    Check((await Call(student, "/api/feed", new { body = "Students cannot post." })).Status == HttpStatusCode.Forbidden, "Students cannot write feed posts");
    Check((await Call(otherEmployer, "/api/feed", new { body = "Unverified company post." })).Status == HttpStatusCode.Conflict, "Unverified employers cannot post");
    Check((await Call(officer, "/api/feed", new { body = "Office post with a vacancy.", jobId = jid })).Status == HttpStatusCode.BadRequest, "Placement Office posts cannot attach an employer's vacancy");
    var employerPostId = employerPost.Json.GetProperty("id").GetGuid();
    var officePostId = officePost.Json.GetProperty("id").GetGuid();
    var feed = (await Call(student, "/api/feed")).Json;
    var shownEmployerPost = feed.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == employerPostId);
    Check(feed.GetArrayLength() == 2 && shownEmployerPost.GetProperty("job").GetProperty("id").GetGuid() == jid
        && !shownEmployerPost.GetProperty("fromPlacementOffice").GetBoolean()
        && feed.EnumerateArray().Any(p => p.GetProperty("authorName").GetString() == "WCC Placement Office"),
        "Feed shows employer and Placement Office posts, newest first, with the attached vacancy");
    var liked = await Call(student, $"/api/feed/{employerPostId}/like", new { });
    Check(liked.Json.GetProperty("liked").GetBoolean() && liked.Json.GetProperty("likes").GetInt32() == 1, "Liking a post counts once");
    var unliked = await Call(student, $"/api/feed/{employerPostId}/like", new { });
    Check(!unliked.Json.GetProperty("liked").GetBoolean() && unliked.Json.GetProperty("likes").GetInt32() == 0, "Liking again removes the like");
    Check((await Call(student, $"/api/feed/{employerPostId}/comments", new { body = "Is this open to OJT students?" })).Status == HttpStatusCode.OK, "Candidates can comment");
    Check((await Call(employer, $"/api/feed/{employerPostId}/comments", new { body = "Yes, OJT students are welcome." })).Status == HttpStatusCode.OK, "Employers can reply");
    var thread = (await Call(student, "/api/feed")).Json.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == employerPostId);
    Check(thread.GetProperty("commentCount").GetInt32() == 2 && thread.GetProperty("comments")[1].GetProperty("authorName").GetString() != "Employer",
        "Comments appear under the post, and employer replies show the company name");
    var employerProfileId = shownEmployerPost.GetProperty("employerId").GetGuid();
    Check((await Call(student, $"/api/feed/follow/{employerProfileId}", new { })).Json.GetProperty("following").GetBoolean(), "Candidates can follow a verified company");
    var followingFeed = (await Call(student, "/api/feed?following=true")).Json;
    Check(followingFeed.GetArrayLength() == 1 && followingFeed[0].GetProperty("id").GetGuid() == employerPostId, "The Following filter shows only followed companies' posts");
    Check((await Call(student, "/api/feed/companies")).Json.EnumerateArray().First().GetProperty("following").GetBoolean(), "Followed companies are listed first");
    Check((await Call(student, $"/api/feed/{employerPostId}/report", new { reason = "Asks applicants for a fee." })).Status == HttpStatusCode.OK, "Candidates can report a post");
    Check((await Call(student, $"/api/feed/{employerPostId}/report", new { reason = "Asks applicants for a fee." })).Status == HttpStatusCode.Conflict, "The same person cannot report the same post twice");
    Check((await Call(employer, $"/api/feed/{employerPostId}/report", new { reason = "Reporting myself." })).Status == HttpStatusCode.BadRequest, "Authors cannot report their own post");
    Check((await Call(student, "/api/feed/reports")).Status == HttpStatusCode.Forbidden, "Candidates cannot open the moderation queue");
    var reports = (await Call(officer, "/api/feed/reports")).Json;
    Check(reports.GetArrayLength() == 1 && reports[0].GetProperty("postId").GetGuid() == employerPostId, "Reported posts reach the Placement Office queue");
    Check((await Call(officer, $"/api/feed/{employerPostId}/moderate", new { hidden = true, reason = "Fee request" })).Status == HttpStatusCode.NoContent, "Placement Office can hide a reported post");
    Check((await Call(student, "/api/feed")).Json.GetArrayLength() == 1 && (await Call(officer, "/api/feed/reports")).Json.GetArrayLength() == 0,
        "Hidden posts leave the feed and their reports are resolved");
    Check((await Call(student, $"/api/feed/{employerPostId}/like", new { })).Status == HttpStatusCode.NotFound, "Hidden posts cannot be liked");
    await Call(officer, $"/api/feed/{employerPostId}/moderate", new { hidden = false });
    Check((await Call(student, "/api/feed")).Json.GetArrayLength() == 2, "Placement Office can restore a post");
    Check((await Call(student, $"/api/feed/{officePostId}", null, HttpMethod.Delete)).Status == HttpStatusCode.Forbidden, "Only the author can delete a post");
    Check((await Call(officer, $"/api/feed/{officePostId}", null, HttpMethod.Delete)).Status == HttpStatusCode.NoContent, "Authors can delete their own post");
    using (var scope = factory.Services.CreateScope())
    {
        // A database created before the feed existed gets the feed tables on startup.
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE feed_reports; DROP TABLE feed_comments; DROP TABLE feed_reactions; DROP TABLE company_follows; DROP TABLE feed_posts;");
        await FeedSchema.EnsureTablesAsync(db);
        await FeedSchema.EnsureTablesAsync(db);
        Check(await db.FeedPosts.CountAsync() == 0 && await db.CompanyFollows.CountAsync() == 0, "Feed tables are added to an existing database, and setup can run repeatedly");
    }
    using (var resume = new MemoryStream())
    {
        using (var document = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(
            resume, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var part = document.AddMainDocumentPart();
            part.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(
                new DocumentFormat.OpenXml.Wordprocessing.Body(
                    new DocumentFormat.OpenXml.Wordprocessing.Paragraph(
                        new DocumentFormat.OpenXml.Wordprocessing.Run(
                            new DocumentFormat.OpenXml.Wordprocessing.Text("Skills: SQL. Email: candidate@example.com")))));
        }
        using var data = new MultipartFormDataContent();
        data.Add(new ByteArrayContent(resume.ToArray()), "file", "resume.docx");
        using var upload = await student.PostAsync($"/api/Students/{sid}/upload-resume", data);
        Check(upload.StatusCode == HttpStatusCode.OK, "Student uploads a DOCX into the comparison workflow");
    }
    var uploadedProfile = await Call(student, $"/api/Students/{sid}");
    var maskedResume = uploadedProfile.Json.GetProperty("resumeText").GetString()!;
    Check(maskedResume.Contains("SQL") && !maskedResume.Contains("candidate@example.com"), "Stored resume text is masked before comparison");
    var comparisonPath = $"/api/Match/evaluate?studentId={sid}&jobPostingId={jid}";
    var comparison = await Call(student, comparisonPath);
    Check(comparison.Status == HttpStatusCode.OK, "Weighted comparison is available for the owner's approved vacancy selection");
    Check(comparison.Json.GetProperty("matchScore").GetDouble() == 50 &&
        comparison.Json.GetProperty("featureContributions").GetArrayLength() == 4 &&
        comparison.Json.GetProperty("strengths")[0].GetString() == "SQL" &&
        comparison.Json.GetProperty("weaknesses")[0].GetString() == "Python",
        "Weighted comparison reports 50 points, matched SQL and missing Python");
    Check((await Call(other, comparisonPath)).Status == HttpStatusCode.Forbidden, "Another candidate cannot read the student's comparison");
    Check((await Call(student, "/api/MatchResults/student/" + sid + "/job/" + jid)).Status == HttpStatusCode.OK, "Candidate can read their own saved recommendation detail");
    Check((await Call(other, "/api/MatchResults/student/" + sid + "/job/" + jid)).Status == HttpStatusCode.Forbidden, "Unrelated candidate cannot read recommendation detail");
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.EmploymentHistories.AddRange(
            new EmploymentHistory { AlumniId = alumniProfileId, CompanyName = "Fixture", Position = "Analyst", StartDate = new DateOnly(2022, 1, 1), EndDate = new DateOnly(2023, 1, 1) },
            new EmploymentHistory { AlumniId = alumniProfileId, CompanyName = "Fixture", Position = "Consultant", StartDate = new DateOnly(2022, 1, 1), EndDate = new DateOnly(2023, 1, 1) });
        await db.SaveChangesAsync();
    }
    var alumniComparisonPath = $"/api/Match/alumni?jobPostingId={jid}";
    var alumniComparison = await Call(alumni, alumniComparisonPath);
    Check(alumniComparison.Status == HttpStatusCode.OK
        && alumniComparison.Json.GetProperty("matchScore").GetDouble() == 55
        && alumniComparison.Json.GetProperty("strengths")[0].GetString() == "SQL"
        && alumniComparison.Json.GetProperty("weaknesses")[0].GetString() == "Python",
        "Alumni DOCX comparison reports SQL, missing Python and experience without counting overlaps twice");
    Check((await Call(employer, alumniComparisonPath)).Status == HttpStatusCode.Forbidden,
        "Employers cannot open the private alumni comparison endpoint");
    Guid criteriaFreeJob, partialCriteriaJob;
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var employerProfile = await db.JobPostings.Where(j => j.Id == jid).Select(j => j.EmployerId).SingleAsync();
        var blank = new JobPosting { EmployerId = employerProfile, Title = "Criteria-free fixture", Description = "Fixture vacancy.", Requirements = "Good attitude", Location = "Quezon City" };
        var partial = new JobPosting { EmployerId = employerProfile, Title = "Partial criteria fixture", Description = "Fixture vacancy.", Requirements = "Program: BS Information Technology", Location = "Quezon City" };
        db.JobPostings.AddRange(blank, partial);
        db.JobApprovals.AddRange(new JobApproval { JobId = blank.Id, Approved = true }, new JobApproval { JobId = partial.Id, Approved = true });
        foreach (var skill in await db.Skills.Where(s => s.Name == "SQL" || s.Name == "Python").ToListAsync())
            db.JobSkills.Add(new JobSkill { JobPostingId = partial.Id, SkillId = skill.Id });
        await db.SaveChangesAsync();
        (criteriaFreeJob, partialCriteriaJob) = (blank.Id, partial.Id);
    }
    var criteriaFree = await Call(student, $"/api/Match/evaluate?studentId={sid}&jobPostingId={criteriaFreeJob}");
    Check(criteriaFree.Status == HttpStatusCode.OK && !criteriaFree.Json.GetProperty("hasCriteria").GetBoolean()
        && criteriaFree.Json.GetProperty("matchScore").GetDouble() == 0
        && criteriaFree.Json.GetProperty("featureContributions").EnumerateArray().All(c => !c.GetProperty("isSpecified").GetBoolean()),
        "A vacancy without matching criteria produces no score instead of full points");
    var partialCriteria = await Call(student, $"/api/Match/evaluate?studentId={sid}&jobPostingId={partialCriteriaJob}");
    var partialParts = partialCriteria.Json.GetProperty("featureContributions").EnumerateArray().ToDictionary(c => c.GetProperty("featureName").GetString()!);
    Check(partialCriteria.Status == HttpStatusCode.OK && partialCriteria.Json.GetProperty("hasCriteria").GetBoolean()
        && partialParts["Program"].GetProperty("value").GetDouble() == 25
        && !partialParts["Certifications"].GetProperty("isSpecified").GetBoolean()
        && !partialParts["Experience"].GetProperty("isSpecified").GetBoolean()
        && partialCriteria.Json.GetProperty("matchScore").GetDouble() == 66.67,
        "Unspecified criteria are excluded (50 of 75 points = 66.67) and 'BS Information Technology' matches BSIT");
    var ranked = await Call(student, "/api/Match/ranked");
    var rankedIds = ranked.Json.EnumerateArray().Select(m => m.GetProperty("jobId").GetGuid()).ToList();
    var rankedScores = ranked.Json.EnumerateArray().ToDictionary(m => m.GetProperty("jobId").GetGuid(), m => m.GetProperty("match"));
    Check(ranked.Status == HttpStatusCode.OK && rankedIds.SequenceEqual(new[] { partialCriteriaJob, jid, criteriaFreeJob })
        && rankedScores[partialCriteriaJob].GetProperty("matchScore").GetDouble() == 66.67
        && rankedScores[jid].GetProperty("matchScore").GetDouble() == 50
        && !rankedScores[criteriaFreeJob].GetProperty("hasCriteria").GetBoolean(),
        "Ranked matches score every published vacancy with the same formula, best first, and list vacancies without criteria last");
    var alumniRanked = await Call(alumni, "/api/Match/ranked");
    Check(alumniRanked.Status == HttpStatusCode.OK
        && alumniRanked.Json.EnumerateArray().Single(m => m.GetProperty("jobId").GetGuid() == jid).GetProperty("match").GetProperty("matchScore").GetDouble() == 55,
        "Alumni ranked matches agree with the single alumni comparison");
    Check((await Call(employer, "/api/Match/ranked")).Status == HttpStatusCode.Forbidden, "Employers cannot request candidate rankings");
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.JobPostings.Where(j => j.Id == criteriaFreeJob || j.Id == partialCriteriaJob).ExecuteDeleteAsync();
    }
    var catalogSkill = await Call(officer, "/api/Skills", new { name = "Front Office Operations", category = 1 });
    Check(catalogSkill.Status == HttpStatusCode.Created, "Placement Officer can add a skill to the catalog");
    Check((await Call(student, "/api/Skills", new { name = "Self-declared skill", category = 1 })).Status == HttpStatusCode.Forbidden,
        "Candidates cannot add skills to the catalog");
    Check((await Call(officer, "/api/Skills/" + catalogSkill.Json.GetProperty("id").GetGuid(), null, HttpMethod.Delete)).Status == HttpStatusCode.NoContent,
        "Placement Officer can remove a catalog skill");
    var applied = await Call(student, "/api/workflow/applications/" + jid, new
    {
        coverNote = "I have C# and SQL skills and would like to apply."
    });
    Check(applied.Status == HttpStatusCode.OK, "Student application commits to database");
    var aid = applied.Json.GetProperty("id").GetGuid();
    var tid = applied.Json.GetProperty("conversationId").GetGuid();
    Check((await Call(student, "/api/workflow/applications/" + jid, new
    {
        coverNote = "Duplicate application must not be saved."
    })).Status == HttpStatusCode.Conflict, "Duplicate applications rejected by workflow");
    Check((await Call(alumni, "/api/workflow/applications/" + jid, new
    {
        coverNote = "I am an alumnus with relevant development experience.",
        shareResumeText = true
    })).Status == HttpStatusCode.OK, "Alumni can apply to real opportunities");
    Check((await Call(employer, "/api/workflow/applications")).Json.GetArrayLength() == 2, "Employer sees its own applicants");
    var ownProfile = await Call(student, $"/api/workflow/candidates/{studentId}/profile");
    Check(ownProfile.Status == HttpStatusCode.OK && ownProfile.Json.GetProperty("program").GetString() == "BSIT"
        && ownProfile.Json.GetProperty("gwa").ValueKind == JsonValueKind.Number, "Candidates can view their own full profile");
    var applicantProfile = await Call(employer, $"/api/workflow/candidates/{studentId}/profile");
    Check(applicantProfile.Status == HttpStatusCode.OK && applicantProfile.Json.GetProperty("gwa").ValueKind == JsonValueKind.Null
        && applicantProfile.Json.GetProperty("applications").GetArrayLength() == 1,
        "Employers can view an applicant's profile, without GWA, alongside the applications to their own vacancies");
    var alumniProfileView = await Call(employer, $"/api/workflow/candidates/{alumniId}/profile");
    Check(alumniProfileView.Status == HttpStatusCode.OK && alumniProfileView.Json.GetProperty("role").GetString() == "Alumni"
        && alumniProfileView.Json.GetProperty("experience").GetArrayLength() == 2
        && alumniProfileView.Json.GetProperty("skills").EnumerateArray().Any(s => s.GetProperty("name").GetString() == "SQL"),
        "Alumni applicant profiles show employment history and skills named in their resume");
    Check((await Call(otherEmployer, $"/api/workflow/candidates/{studentId}/profile")).Status == HttpStatusCode.NotFound, "Employers cannot view candidates who did not apply to them");
    Check((await Call(other, $"/api/workflow/candidates/{studentId}/profile")).Status == HttpStatusCode.Forbidden, "Candidates cannot view each other's profiles");
    Check((await Call(officer, $"/api/workflow/candidates/{studentId}/profile")).Status == HttpStatusCode.Forbidden, "Staff do not read candidate profiles through this endpoint");
    Check((await Call(admin, "/api/workflow/applications")).Json.EnumerateArray().All(a => a.GetProperty("candidateUserId").ValueKind == JsonValueKind.Null),
        "Staff application summaries do not expose candidate account IDs");
    Check((await Call(employer, "/api/workflow/applications")).Json.EnumerateArray().Any(a => a.TryGetProperty("resumeText", out var t) && t.ValueKind == JsonValueKind.String && t.GetString()!.Contains("C# and SQL")), "Only candidate-consented resume text is included in recruitment records");
    Check((await Call(employer, "/api/JobPostings/" + jid)).Json.GetProperty("applications").GetInt32() == 2, "Application count updates with the saved submissions");
    var staffApplications = await Call(admin, "/api/workflow/applications");
    Check(staffApplications.Status == HttpStatusCode.OK && staffApplications.Json.GetArrayLength() == 2 &&
        staffApplications.Json.EnumerateArray().All(a => a.GetProperty("candidateName").GetString() == "Private candidate"
            && a.GetProperty("resumeText").ValueKind == JsonValueKind.Null
            && a.GetProperty("coverNote").GetString() == ""
            && a.GetProperty("conversationId").ValueKind == JsonValueKind.Null),
        "Admin receives application summaries without private applicant data");
    var staffStudent = await Call(admin, "/api/Students/" + sid);
    Check(staffStudent.Status == HttpStatusCode.OK &&
        staffStudent.Json.GetProperty("resumeText").ValueKind == JsonValueKind.Null,
        "Admin cannot read student resume text through the student profile");
    Check((await Call(admin, "/api/workflow/inbox/" + tid)).Status == HttpStatusCode.Forbidden,
        "Admin cannot read a private recruitment conversation");
    Check((await Call(otherEmployer, "/api/workflow/applications")).Json.GetArrayLength() == 0, "Other employer cannot list these applicants");
    Check((await Call(other, "/api/workflow/inbox/" + tid)).Status == HttpStatusCode.Forbidden, "Conversation content rejects unrelated candidate");
    Check((await Call(otherEmployer, "/api/workflow/inbox/" + tid)).Status == HttpStatusCode.Forbidden, "Conversation content rejects unrelated employer");
    Check((await Call(student, "/api/workflow/applications/" + aid + "/status", new
    {
        status = "Hired"
    })).Status == HttpStatusCode.BadRequest, "Candidate cannot hire themselves");
    Check((await Call(employer, "/api/workflow/applications/" + aid + "/status", new
    {
        status = "Hired"
    })).Status == HttpStatusCode.Conflict, "Invalid recruitment transition is rejected");
    foreach (var status in new[] { "Under review", "Shortlisted", "Interview", "Offered", "Hired" })
        Check((await Call(employer, "/api/workflow/applications/" + aid + "/status", new
        {
            status,
            note = "Please check your next step."
        })).Status == HttpStatusCode.NoContent, "Employer status transition: " + status);
    Check((await Call(student, "/api/Placements/student/" + sid)).Json.GetArrayLength() == 1, "Hired student application creates a placement record");
    var messages = (await Call(student, "/api/workflow/inbox/" + tid)).Json.GetProperty("messages");
    Check(messages.GetArrayLength() == 6 && messages.EnumerateArray().Any(x => x.GetProperty("body").GetString()!.Contains("Hired")), "Candidate inbox receives hiring updates transactionally");
    Check((await Call(employer, "/api/workflow/inbox/" + tid, new
    {
        message = "Welcome to the next step."
    })).Status == HttpStatusCode.NoContent, "Employer can send recruitment message");
    Check((await Call(student, "/api/workflow/support", new
    {
        subject = "Need guidance",
        message = "Please help me prepare for my interview.",
        aiExcerpt = "Selected text",
        shareAiExcerpt = false
    })).Status == HttpStatusCode.BadRequest, "AI context cannot be forwarded without explicit consent");
    var support = await Call(student, "/api/workflow/support", new
    {
        subject = "Interview guidance",
        message = "Please help me prepare for this interview.",
        aiExcerpt = "Selected AI advice only",
        shareAiExcerpt = true
    });
    Check(support.Status == HttpStatusCode.OK, "Selected AI excerpt is shared through an explicit support request");
    var supportId = support.Json.GetProperty("id").GetGuid();
    Check((await Call(employer, "/api/workflow/inbox/" + supportId)).Status == HttpStatusCode.Forbidden, "Employer cannot read candidate placement-support thread");
    Check((await Call(officer, "/api/workflow/inbox/" + supportId, new
    {
        message = "We can help. Start with your introduction."
    })).Status == HttpStatusCode.NoContent, "Placement Officer replies to support request");
    Check((await Call(student, "/api/workflow/inbox/" + supportId)).Json.GetProperty("messages").GetArrayLength() == 2, "Candidate can read the human staff reply");
    Check((await Call(officer, "/api/workflow/inbox/" + supportId + "/resolve", new
    {
        resolved = true
    })).Status == HttpStatusCode.NoContent, "Staff resolves support request");
    Check((await Call(student, "/api/workflow/inbox/" + supportId, new
    {
        message = "Reply to resolved thread"
    })).Status == HttpStatusCode.Conflict, "Resolved support thread cannot silently accept a reply");
    Check((await Call(officer, "/api/workflow/inbox/" + supportId + "/resolve", new
    {
        resolved = false
    })).Status == HttpStatusCode.NoContent, "Staff can reopen support request");
    Check((await Call(employer, "/api/Employers/" + cid, new
    {
        userId = employerId,
        companyName = "Changed Fixture Company",
        industry = "Technology"
    }, HttpMethod.Put)).Status == HttpStatusCode.NoContent, "Employer profile changes are saved");
    Check((await Call(anonymous, "/api/JobPostings/active")).Json.GetArrayLength() == 0, "Changed company profile resets verification before public visibility");
    await Call(officer, "/api/workflow/staff/employers/" + cid + "/verify", new
    {
        resolved = true, reviewed = true
    });
    Check((await Call(employer, "/api/JobPostings/" + jid, new
    {
        employerId = cid,
        title = "Changed Developer",
        description = "Updated opportunity",
        requirements = "C#",
        location = "Quezon City",
        employmentType = 1,
        isActive = true
    }, HttpMethod.Put)).Status == HttpStatusCode.NoContent, "Employer can update an owned vacancy through the API");
    Check((await Call(anonymous, "/api/JobPostings/active")).Json.GetArrayLength() == 0, "Edited vacancy is withheld until staff reviews it again");
    await Call(officer, "/api/workflow/staff/jobs/" + jid + "/approve", new
    {
        resolved = true, reviewed = true
    });
    using (var scope = factory.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var expired = await db.JobPostings.SingleAsync(j => j.Id == jid);
        expired.Deadline = DateTime.UtcNow.Date.AddTicks(1);
        await db.SaveChangesAsync();
    }
    Check((await Call(student, "/api/JobPostings/" + jid)).Status == HttpStatusCode.NotFound, "Vacancy detail hides deadlines already passed earlier today");
    Check((await Call(other, "/api/workflow/applications/" + jid, new
    {
        coverNote = "This application must be rejected after the deadline."
    })).Status == HttpStatusCode.Conflict, "Application cannot bypass a deadline that expired today");
    // Verify database concurrency protection independently of HTTP timing.
    using (var scope1 = factory.Services.CreateScope())
    using (var scope2 = factory.Services.CreateScope())
    {
        var first = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
        var second = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
        var stale = await first.Conversations.SingleAsync(c => c.Id == supportId);
        var current = await second.Conversations.SingleAsync(c => c.Id == supportId);
        current.Status = "Resolved";
        await second.SaveChangesAsync();
        stale.UpdatedAt = DateTime.UtcNow.AddSeconds(1);
        try
        {
            await first.SaveChangesAsync();
            Check(false, "Concurrent support resolution must prevent a stale update");
        }
        catch (DbUpdateConcurrencyException) { Check(true, "Concurrent support resolution prevents a stale writer from reopening or modifying the request"); }
    }
    Check((await Call(admin, "/api/workflow/staff/users/" + studentId + "/state", new
    {
        resolved = false
    })).Status == HttpStatusCode.NoContent, "Admin deactivates account");
    Check((await Call(student, "/api/workflow/inbox")).Status == HttpStatusCode.Unauthorized, "Existing JWT is rejected immediately after deactivation");
    Check((await Call(admin, "/api/workflow/staff/users/" + studentId + "/state", new
    {
        resolved = true
    })).Status == HttpStatusCode.NoContent, "Admin reactivates account");
    var overview = (await Call(officer, "/api/workflow/staff")).Json;
    Check(overview.GetProperty("applications").GetInt32() == 2 && overview.GetProperty("audit").GetArrayLength() > 10, "Staff dashboard returns actual counts and audit events");
    Check(File.Exists(Path.Combine(temp, "jobmatch.db")), "Application, message and account records persist to a real database file");

    // Sample data: realistic fictional records that can be added and removed without touching real accounts.
    Check((await UploadRoster(officer, "Student ID,First name,Last name,Program,Year level,Graduation date,GWA,Status\n22-SD10001,Real,Registrant,BSIT,Graduating,2026-06-15,1.80,Enrolled\n")).Status == HttpStatusCode.OK,
        "A real roster row can use the SD campus code");
    var boardBefore = (await Call(anonymous, "/api/jobboard")).Json.GetArrayLength();
    Check((await Call(student, "/api/sample-data", new { })).Status == HttpStatusCode.Forbidden, "Students cannot add sample data");
    var added = await Call(officer, "/api/sample-data", new { });
    Check(added.Status == HttpStatusCode.OK && added.Json.GetProperty("companies").GetInt32() == 7 && added.Json.GetProperty("vacancies").GetInt32() == 150
        && added.Json.GetProperty("accounts").GetInt32() == 18 && added.Json.GetProperty("posts").GetInt32() == 24, "Placement Office adds sample companies, vacancies, accounts and feed posts");
    Check((await Call(officer, "/api/sample-data", new { })).Status == HttpStatusCode.Conflict, "Sample data can't be added twice");
    Check((await Call(anonymous, "/api/jobboard")).Json.GetArrayLength() == boardBefore + 150, "Sample vacancies are published on the job board");
    var credentials = await File.ReadAllTextAsync(Path.Combine(temp, "SAMPLE-ACCOUNTS.txt"));
    var samplePassword = credentials.Split('\n').First(line => line.StartsWith("Password for every account")).Split(": ")[1].Trim();
    var sampleLogin = await Call(anonymous, "/api/Auth/login", new { email = "andrea.lim@" + JobMatchAI.Middleware.SampleData.Domain, password = samplePassword });
    Check(sampleLogin.Status == HttpStatusCode.OK && !credentials.Contains("$argon2"), "Sample accounts sign in with the privately stored password");
    var sampleStudent = factory.CreateClient();
    sampleStudent.DefaultRequestHeaders.Authorization = new("Bearer", sampleLogin.Json.GetProperty("token").GetString());
    Check((await Call(sampleStudent, "/api/academic-records/me")).Json.GetProperty("status").GetString() == "Not verified",
        "Sample data never overwrites an existing roster row, so a sample student whose ID is taken stays unverified");
    var carloLogin = await Call(anonymous, "/api/Auth/login", new { email = "carlo.bautista@" + JobMatchAI.Middleware.SampleData.Domain, password = samplePassword });
    var carlo = factory.CreateClient();
    carlo.DefaultRequestHeaders.Authorization = new("Bearer", carloLogin.Json.GetProperty("token").GetString());
    Check((await Call(carlo, "/api/academic-records/me")).Json.GetProperty("status").GetString() == "Verified", "Other sample students are verified against the sample registrar rows");
    var sampleRanked = (await Call(sampleStudent, "/api/Match/ranked")).Json;
    Check(sampleRanked.GetArrayLength() >= 15 && sampleRanked[0].GetProperty("title").GetString() == "Junior .NET Developer", "A sample IT student's best match is the IT vacancy");
    Check((await Call(anonymous, "/api/Auth/login", new { email = "placement-office@" + JobMatchAI.Middleware.SampleData.Domain, password = samplePassword })).Status != HttpStatusCode.OK, "The sample Placement Office account can't sign in");
    var samplePost = (await Call(student, "/api/feed")).Json[0].GetProperty("id").GetGuid();
    Check((await Call(student, $"/api/feed/{samplePost}/like", new { })).Status == HttpStatusCode.OK, "A real user can like a sample post");
    Check((await Call(officer, "/api/sample-data", null, HttpMethod.Delete)).Json.GetProperty("removedAccounts").GetInt32() == 18, "Removing sample data deletes the 18 sample accounts");
    Check(!(await Call(officer, "/api/sample-data")).Json.GetProperty("present").GetBoolean() && (await Call(anonymous, "/api/jobboard")).Json.GetArrayLength() == boardBefore
        && !File.Exists(Path.Combine(temp, "SAMPLE-ACCOUNTS.txt")), "After removal no sample vacancies, accounts or password file remain");
    Check((await Call(student, "/api/Users/me")).Status == HttpStatusCode.OK && (await Call(officer, "/api/academic-records/summary")).Json.GetProperty("records").GetInt32() == 4,
        "Real accounts and real registrar rows (even in the SD range) survive sample removal");
    // Password reset by emailed code. Use a dedicated synthetic visitor so earlier
    // registration/login checks cannot exhaust this scenario's authentication quota.
    using var resetVisitor = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });
    resetVisitor.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.66");
    var decoy = await Call(resetVisitor, "/api/Auth/password-reset-code", new { email = "nobody-here@example.test" });
    Check(decoy.Status == HttpStatusCode.OK && decoy.Json.TryGetProperty("verificationId", out _) && !FixtureMail.ResetCodes.ContainsKey("nobody-here@example.test"),
        "Reset requests for unknown emails look the same but send nothing");
    Check((await Call(resetVisitor, "/api/Auth/password-reset-code", new { email = "officer@example.test" })).Status == HttpStatusCode.OK && !FixtureMail.ResetCodes.ContainsKey("officer@example.test"),
        "Staff passwords can't be reset by email");
    var resetRequest = await Call(resetVisitor, "/api/Auth/password-reset-code", new { email = "OTHER@example.test" });
    var resetId = resetRequest.Json.GetProperty("verificationId").GetString();
    var resetCode = FixtureMail.ResetCodes["other@example.test"];
    Check((await Call(resetVisitor, "/api/Auth/reset-password", new { email = "other@example.test", verificationId = resetId, verificationCode = resetCode, newPassword = "short" })).Status == HttpStatusCode.BadRequest,
        "A new password must be at least 8 characters");
    Check((await Call(resetVisitor, "/api/Auth/reset-password", new { email = "other@example.test", verificationId = resetId, verificationCode = resetCode == "000000" ? "111111" : "000000", newPassword = "FixtureResetPass456!" })).Status == HttpStatusCode.BadRequest,
        "A wrong reset code is refused");
    Check((await Call(resetVisitor, "/api/Auth/reset-password", new { email = "other@example.test", verificationId = resetId, verificationCode = resetCode, newPassword = "FixtureResetPass456!" })).Status == HttpStatusCode.NoContent,
        "A valid reset code sets a new password");
    var replay = await Call(resetVisitor, "/api/Auth/reset-password", new { email = "other@example.test", verificationId = resetId, verificationCode = resetCode, newPassword = "AnotherPass789!" });
    Console.WriteLine($"Reset replay HTTP status: {(int)replay.Status} ({replay.Status}); expected 400");
    Check(replay.Status == HttpStatusCode.BadRequest, "A reset code can be used only once");
    Check((await Call(other, "/api/Users/me")).Status == HttpStatusCode.Unauthorized, "Resetting a password signs out existing sessions");
    // Signed in as a separate visitor: earlier checks use up most of the 30-a-minute sign-in allowance.
    async Task<HttpStatusCode> LoginAs(string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login") { Content = JsonContent.Create(new { email = "other@example.test", password }) };
        request.Headers.Add("X-Forwarded-For", "203.0.113.77");
        using var response = await anonymous.SendAsync(request);
        return response.StatusCode;
    }
    Check(await LoginAs("FixtureOnlyPass123!") == HttpStatusCode.BadRequest && await LoginAs("FixtureResetPass456!") == HttpStatusCode.OK,
        "After a reset only the new password signs in");
    Check((await Call(student, "/api/Users/me")).Status == HttpStatusCode.OK, "Other users stay signed in after someone else's reset");

    async Task<HttpStatusCode> SignInFrom(string visitor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login") { Content = JsonContent.Create(new { email = "nobody@example.test", password = "Wrong-password-1" }) };
        request.Headers.Add("X-Forwarded-For", visitor);
        using var response = await anonymous.SendAsync(request);
        return response.StatusCode;
    }
    var allowed = 0;
    for (var attempt = 0; attempt < 30; attempt++)
        if (await SignInFrom("203.0.113.10") != HttpStatusCode.TooManyRequests)
            allowed++;
    Check(allowed == 30 && await SignInFrom("203.0.113.10") == HttpStatusCode.TooManyRequests,
        "One visitor is limited to 30 sign-in attempts a minute");
    Check(await SignInFrom("203.0.113.20") == HttpStatusCode.BadRequest,
        "Another visitor can still sign in while the first is rate limited");
    Console.WriteLine($"{count} actual API/database checks passed. Synthetic accounts only; no live Gemini calls.");
}
finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Environment.SetEnvironmentVariable("Data__Directory", priorDataDirectory); if (Directory.Exists(temp)) Directory.Delete(temp, true); }

sealed class FixtureMail : IRegistrationMail
{
    public static readonly Dictionary<string,string> Codes=[];
    public static bool Fail;
    public Task Send(string email,string code){if(Fail)throw new System.Net.Mail.SmtpException("Controlled mail failure");Codes[email]=code;return Task.CompletedTask;}
    public static readonly Dictionary<string,string> ResetCodes=[];
    public Task SendReset(string email,string code){if(Fail)throw new System.Net.Mail.SmtpException("Controlled mail failure");ResetCodes[email]=code;return Task.CompletedTask;}
}
