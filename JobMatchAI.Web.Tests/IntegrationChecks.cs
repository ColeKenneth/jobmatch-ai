using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Services;
using JobMatchAI.Web.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

static class IntegrationChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        check(CareerExamples.Search().Count == 150, "Career exploration catalog has 150 illustrative postings");
        check(JobMatchAI.Domain.AcademicPrograms.All.All(p => CareerExamples.Search(p.Code).Count == 10), "Every registration program has ten career examples");
        check(JobMatchAI.Domain.AcademicPrograms.All.All(p => new[] { "FullTime", "PartTime", "Internship" }.All(t => CareerExamples.Search(p.Code, t).Count > 0)), "Every program has full-time, part-time and OJT examples");
        check(CareerExamples.Search("BSIT", "Internship", "Software Testing").Count == 1 && CareerExamples.Search("BSN", "Internship", "Software Testing").Count == 0, "Career examples respect search, course and employment filters");
        var fixture = new CareerFixtureHandler();
        var privateData=Path.Combine(Path.GetTempPath(),"jobmatch-web-tests-"+Guid.NewGuid().ToString("N"));
        await using var factory = new WebApplicationFactory<WebAssemblyMarker>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseContentRoot(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../JobMatchAI.Web")));
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["Gemini:ApiKey"] = "fixture-key", ["Gemini:Model"] = "fixture-model", ["Data:Directory"] = privateData }));
            builder.ConfigureServices(services => { services.RemoveAll<IHttpClientFactory>(); services.AddSingleton<IHttpClientFactory>(new FixtureFactory(fixture)); });
        });
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        foreach (var path in new[] { "/", "/jobs", "/skills", "/about", "/getting-started", "/login", "/register", "/privacy" })
            check((await client.GetAsync(path)).StatusCode == HttpStatusCode.OK, "Razor page renders: " + path);
        var registration=await client.GetStringAsync("/register");
        check(registration.Contains("/registration/code") && !registration.Contains("one-time-code") && registration.Contains("/privacy"),"Registration includes email-code and privacy acknowledgement controls");
        check(registration.Contains("jm-registration-email") && registration.Contains("/images/jobmatch/current/campus.jpg"), "Registration uses the full-panel campus photo layout");
        check((await client.PostAsync("/registration/code",new FormUrlEncodedContent(new Dictionary<string,string>{{"email","fixture@example.test"},{"privacyAccepted","true"}}))).StatusCode==HttpStatusCode.BadRequest,"Code sending requires an antiforgery token");
        var about = await client.GetStringAsync("/about");
        check(about.Contains("About WCC JobMatchAI") && about.Contains("/images/jobmatch/current/campus.jpg") && about.Contains("id=\"campus-location\""), "About page keeps the campus photo and the map the footer links to");
        check(about.Contains("<iframe") && about.Contains("openstreetmap.org/export/embed.html") && about.Contains("google.com/maps/search/"), "About contains the embedded campus map and Google Maps fallback link");
        var home = await client.GetStringAsync("/");
        check(home.Split("data-catchat-toggle").Length == 2 && home.Contains("robot-cat") && home.Contains("Jay-Jay"),
            "Home renders Jay-Jay, the robot cat, exactly once");
        check(home.Contains("Fixture Developer"), "Home renders real-shaped backend job data");
        check(home.Contains("Remote openings from other sites") && !home.Contains("Featured active job postings"), "Homepage promotes external openings instead of the empty featured section");
        var exampleSearch = await client.GetStringAsync("/jobs?program=BSIT&q=QA%20Analyst");
        check(exampleSearch.Contains("QA Analyst") && exampleSearch.Contains("Career example") && !exampleSearch.Contains("No WCC vacancies match your search"), "Matching career examples replace the large empty vacancy panel");
        var board = WebUtility.HtmlDecode(await client.GetStringAsync("/jobs"));
        check(board.Contains("Fixture Employer") && board.Contains("₱20,000–₱25,000 / month") && board.Contains("Posted 2 days ago") && board.Contains("Selected job"),
            "Job board cards show company, salary and posting age, with the first job open in the side panel");
        check(board.IndexOf("Fixture Developer", StringComparison.Ordinal) < board.IndexOf("Remote openings from other sites", StringComparison.Ordinal),
            "WCC vacancies are listed before remote openings from other sites");
        check((await client.GetStringAsync("/jobs?q=nothing-matches-this")).Contains("No WCC vacancies match your search"), "A search with no results explains how to widen it");
        check((await client.GetStringAsync("/jobs/" + CareerFixtureHandler.JobId)).Contains("Fixture Employer"), "Job page shows the company of a published vacancy");
        var guide = await client.GetStringAsync("/getting-started");
        check(guide.Contains("jobmatch-introduction.mp4") && !guide.Contains("1 min 38"), "Video port retains controls without the removed duration badge");
        check((await client.GetAsync("/dashboard")).StatusCode == HttpStatusCode.Redirect, "Workspace requires authentication");
        check((await client.GetAsync("/portal/resume/download")).StatusCode==HttpStatusCode.Redirect,"Original resume download requires authentication");
        check((await client.GetAsync("/portal/resume/preview")).StatusCode==HttpStatusCode.Redirect,"Resume preview requires authentication");
        check((await client.GetAsync("/device-preview.html")).StatusCode==HttpStatusCode.OK,"Device preview is available from the web server");
        check((await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode == HttpStatusCode.BadRequest, "Unsafe requests require antiforgery tokens");
        string Token(string html) => WebUtility.HtmlDecode(Regex.Match(html, "name=\"_token\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        async Task<HttpResponseMessage> Post(string path, Dictionary<string, string> values)
        {
            if (path is "/login" or "/register")
            {
                // Signed-in visitors are sent to their workspace, so switch accounts by logging out first.
                using var probe = await client.GetAsync(path);
                if (probe.StatusCode == HttpStatusCode.Redirect)
                {
                    check(probe.Headers.Location?.OriginalString == "/dashboard", "Signed-in visitors opening " + path + " go to their workspace");
                    await client.PostAsync("/logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(await client.GetStringAsync("/portal/account")) }));
                }
            }
            values["_token"] = Token(await client.GetStringAsync(path));
            return await client.PostAsync(path, new FormUrlEncodedContent(values));
        }
        var visitorHome = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        check(visitorHome.Contains("data-catchat") && visitorHome.Contains("robot-cat") && visitorHome.Contains("Sign in so we can chat") && !visitorHome.Contains("data-catchat-form"),
            "Visitors see the cat assistant on the home page, which asks them to sign in before chatting");
        var forgot = await client.GetStringAsync("/forgot-password");
        check(forgot.Contains("Send code") && (await client.GetStringAsync("/login")).Contains("Forgot password?"), "Sign-in links to a forgot-password page");
        var codeStep = WebUtility.HtmlDecode(await (await client.PostAsync("/forgot-password/code", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(forgot), ["email"] = "fixture@example.test" }))).Content.ReadAsStringAsync());
        check(codeStep.Contains("If this email has an account, a code is on its way") && codeStep.Contains("Change password"), "Requesting a reset code moves to the code and new-password step without saying whether the account exists");
        var mismatch = WebUtility.HtmlDecode(await (await client.PostAsync("/forgot-password", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(codeStep), ["Email"] = "fixture@example.test", ["VerificationId"] = new string('a', 32), ["VerificationCode"] = "123456", ["NewPassword"] = "BrandNewPass1", ["ConfirmPassword"] = "Different1" }))).Content.ReadAsStringAsync());
        check(mismatch.Contains("The passwords don't match") && fixture.PasswordResets == 0, "Mismatched new passwords are caught before contacting the API");
        var reset = await client.PostAsync("/forgot-password", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(codeStep), ["Email"] = "fixture@example.test", ["VerificationId"] = new string('a', 32), ["VerificationCode"] = "123456", ["NewPassword"] = "BrandNewPass1", ["ConfirmPassword"] = "BrandNewPass1" }));
        check(reset.StatusCode == HttpStatusCode.Redirect && reset.Headers.Location?.OriginalString == "/login" && fixture.PasswordResets == 1, "A valid code changes the password and returns to sign in");
        var login = await Post("/login", new()
        {
            ["Email"] = "fixture@example.test",
            ["Password"] = "wrong"
        });
        check(login.StatusCode == HttpStatusCode.OK && (await login.Content.ReadAsStringAsync()).Contains("Unable to sign in") && (!login.Headers.TryGetValues("Set-Cookie", out var rejectedCookies) || !rejectedCookies.Any(x => x.StartsWith("JobMatch.CSharp=", StringComparison.Ordinal))), "Invalid credentials do not sign in");
        login = await Post("/login", new()
        {
            ["Email"] = "fixture@example.test",
            ["Password"] = "FixturePass123!"
        });
        check(login.StatusCode == HttpStatusCode.Redirect, "Valid backend authentication signs in");
        check(login.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(v => v.Contains("httponly", StringComparison.OrdinalIgnoreCase) && v.Contains("secure", StringComparison.OrdinalIgnoreCase)), "Authentication uses protected Secure/HttpOnly cookies on HTTPS");
        check((await client.GetStringAsync("/dashboard")).Contains("Test Learner"), "Authenticated dashboard renders the user's workspace");
        check((await client.GetAsync("/login")).Headers.Location?.OriginalString == "/dashboard" && (await client.GetAsync("/register")).Headers.Location?.OriginalString == "/dashboard",
            "Signed-in visitors opening login or registration go to their workspace");
        var dashboardHtml = await client.GetStringAsync("/dashboard");
        check(dashboardHtml.Contains("Profile strength") && dashboardHtml.Contains("aria-current=\"page\""), "Dashboard shows the profile-strength checklist and marks the current page in navigation");
        var externalPage = await client.GetStringAsync("/portal/applications");
        check(externalPage.Contains("Your application plan") && externalPage.Contains("Planned") && externalPage.Contains("not submitted"), "My Applications has populated plans without pretending to submit them");
        check(externalPage.Contains("Source Role One") && externalPage.Contains("https://remotive.com/remote-jobs/"), "Application plan uses source listing identity and canonical URL");
        check((await client.PostAsync("/portal/applications/external/1/applied", new FormUrlEncodedContent(new Dictionary<string,string>{{"confirmed","true"}}))).StatusCode==HttpStatusCode.BadRequest, "External tracker writes require antiforgery protection");
        var trackerToken=Token(externalPage);
        var unconfirmed=await client.PostAsync("/portal/applications/external/1/applied",new FormUrlEncodedContent(new Dictionary<string,string>{{"_token",trackerToken},{"confirmed","false"}}));
        check(unconfirmed.StatusCode==HttpStatusCode.BadRequest,"External application is not marked applied without explicit confirmation");
        var confirmed=await client.PostAsync("/portal/applications/external/1/applied",new FormUrlEncodedContent(new Dictionary<string,string>{{"_token",trackerToken},{"confirmed","true"}}));
        check(confirmed.StatusCode==HttpStatusCode.Redirect && (await client.GetStringAsync("/portal/applications")).Contains("marked by you"),"Confirmed external application is labeled as self-reported");
        var unknownPlan=await client.PostAsync("/portal/applications/external/999/applied",new FormUrlEncodedContent(new Dictionary<string,string>{{"_token",trackerToken},{"confirmed","true"}}));
        check(unknownPlan.StatusCode==HttpStatusCode.NotFound,"Unknown application plan ID cannot create a fake status");
        using(var draftResume = new MultipartFormDataContent())
        {
            draftResume.Add(new StringContent(Token(await client.GetStringAsync("/portal/resume"))), "_token");
            draftResume.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF fixture")), "file", "draft.pdf");
            var draftResult = await client.PostAsync("/portal/resume", draftResume);
            var draftPage = await client.GetStringAsync("/portal/resume");
            check(draftResult.StatusCode == HttpStatusCode.Redirect && fixture.Student != null && fixture.Uploads == 1, "Resume upload creates a career record without registrar fields");
        }
        // The career save route is POST-only; obtain the antiforgery token from its actual GET form.
        var careerEditHtml = await client.GetStringAsync("/portal/profile/edit");
        var careerToken = Token(careerEditHtml);
        check(!string.IsNullOrWhiteSpace(careerToken) && careerEditHtml.Contains("/portal/profile/career"), "Career edit provides a protected save form");
        using var rejectedCareer = await client.PostAsync("/portal/profile/career", new FormUrlEncodedContent(new Dictionary<string, string> { ["Program"] = "BSMT" }));
        check(rejectedCareer.StatusCode == HttpStatusCode.BadRequest, "Career program save requires antiforgery token");
        var profile = await client.PostAsync("/portal/profile/career", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = careerToken, ["Program"] = "BSMT" }));
        check(profile.StatusCode == HttpStatusCode.Redirect && fixture.Student?.UserId == CareerFixtureHandler.UserId && fixture.Student.Id == CareerFixtureHandler.StudentId, "Career setup uses server-resolved identity");
        check(fixture.Uploads == 1 && fixture.Student?.Program == "BSMT", "Career program selection supports Medical Technology without uploading again");
        check(!(await client.GetStringAsync("/portal/profile/edit")).Contains("name=\"Gwa\""), "Career edit does not request GWA");
        var resumeHtml = await client.GetStringAsync("/portal/resume");
        using var upload = new MultipartFormDataContent();
        upload.Add(new StringContent(Token(resumeHtml)), "_token");
        upload.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("fixture")), "file", "resume.exe");
        var result = await client.PostAsync("/portal/resume", upload);
        check(result.StatusCode == HttpStatusCode.OK && fixture.Uploads == 1, "Resume rejects unsupported file extensions");
        using var pdf = new MultipartFormDataContent();
        pdf.Add(new StringContent(Token(await client.GetStringAsync("/portal/resume"))), "_token");
        pdf.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF fixture")), "file", "resume.pdf");
        result = await client.PostAsync("/portal/resume", pdf);
        check(result.StatusCode == HttpStatusCode.Redirect && fixture.Uploads == 2, "Valid-shaped resume is forwarded to the authenticated career API");
        foreach (var path in new[] { "/portal/profile", "/portal/resume", "/portal/skills", "/portal/recommendations", "/portal/placements", "/employers", "/employers/" + CareerFixtureHandler.EmployerId, "/jobs/" + CareerFixtureHandler.JobId, "/portal/assistant" })
            check((await client.GetAsync(path)).StatusCode == HttpStatusCode.OK, "Authenticated page renders: " + path);
        var originalStudent = fixture.Student!;
        fixture.Student = originalStudent with { ResumeText = "Skills\nPatient care\nCertifications: None" };
        var noCertDashboard = await client.GetStringAsync("/dashboard");
        check(!noCertDashboard.Contains("Review certifications") && !noCertDashboard.Contains("Add a certification"), "Workspace skips certification checklist when resume has none");
        check((await client.GetStringAsync("/portal/resume")).Contains("Do you have any certifications not listed in your resume?"), "Resume review offers optional manual credential entry");
        var noCredentials = await client.GetStringAsync("/portal/skills");
        check(!noCredentials.Contains("name=\"IssuingAuthority\"") && noCredentials.Contains("Continue to job matches"), "No detected certification hides the form and allows continuation");
        check((await client.GetStringAsync("/portal/skills?addCertification=true")).Contains("name=\"IssuingAuthority\""), "Manual optional certification entry remains accessible");
        fixture.Student = originalStudent with { ResumeText = "Certifications\nBasic Life Support" };
        check((await client.GetStringAsync("/dashboard")).Contains("Review certifications"), "Workspace shows certification review when resume contains credentials");
        var withCredentials = await client.GetStringAsync("/portal/skills");
        check(withCredentials.Contains("name=\"IssuingAuthority\"") && withCredentials.Contains("value=\"Basic Life Support\""), "Detected non-IT certification opens and prefills optional form");
        fixture.Student = originalStudent;
        var matchesPage = WebUtility.HtmlDecode(await client.GetStringAsync("/portal/recommendations?courseOnly=false"));
        check(matchesPage.Contains("82%") && matchesPage.Contains("Strong match") && matchesPage.Contains("Missing: Python")
            && matchesPage.Contains("Not scored") && matchesPage.IndexOf("Fixture Developer") < matchesPage.IndexOf("Unscored Assistant"),
            "Job matches list every vacancy ranked by score, with unscored vacancies last and the best match's breakdown open");
        check(!(await client.GetStringAsync("/jobs?program=BSMT")).Contains("Fixture Developer"), "Course filter excludes vacancies explicitly targeting another program");
        check((await client.GetStringAsync("/jobs?program=BSIT")).Contains("Fixture Developer"), "Course filter includes vacancies accepting the selected program");
        var defaultCourseBoard = WebUtility.HtmlDecode(await client.GetStringAsync("/jobs"));
        check(!defaultCourseBoard.Contains("Fixture Developer") && defaultCourseBoard.Contains("Laboratory Records Associate") && !defaultCourseBoard.Contains("Software Testing Intern"),
            "Default job board respects the registered BSMT program for vacancies and career examples");
        var studentJobs = WebUtility.HtmlDecode(await client.GetStringAsync("/jobs?program=all"));
        check(studentJobs.Contains("82% match") && studentJobs.Contains("82% match · see why"), "Job board cards and the job panel show the candidate's match score");
        check(studentJobs.Contains("courseOnly=false#match-detail"), "Job panel comparison link explicitly allows cross-course matches");
        var directMatch = WebUtility.HtmlDecode(await client.GetStringAsync("/portal/recommendations?jobId=" + CareerFixtureHandler.JobId + "&courseOnly=false"));
        check(directMatch.Contains("82%") && directMatch.Contains("Missing: Python") && directMatch.Contains("Score breakdown") && !directMatch.Contains("That vacancy is not available in these results"),
            "Cross-course comparison opens the selected vacancy with its real match breakdown");
        check(WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard")).Contains("Top matches"), "Dashboard shows the candidate's top matches");
        fixture.SkillRows = [new StudentSkillDto { Id = CareerFixtureHandler.ThreadId, StudentId = CareerFixtureHandler.StudentId, SkillId = CareerFixtureHandler.SqlSkillId, ProficiencyLevel = 3 }];
        var studentBoard = WebUtility.HtmlDecode(await client.GetStringAsync("/jobs?program=all&sort=match"));
        check(studentBoard.Contains("You have 1 of 2 skills") && studentBoard.Contains("✓ SQL") && studentBoard.Contains("You have 1 of 2 required skills"),
            "Signed-in students see how many required skills they have on cards and in the job panel");
        fixture.SkillRows = [];
        var rawFeed = await client.GetStringAsync("/feed");
        var feedPage = WebUtility.HtmlDecode(rawFeed);
        check(feedPage.Contains("Fixture Employer") && feedPage.Contains("✓ Verified employer") && feedPage.Contains("Is this open to OJT?")
            && feedPage.Contains("View job") && feedPage.Contains("Companies to follow") && !feedPage.Contains("Share a hiring update"),
            "Feed shows employer posts with the attached job, comments and companies to follow; students get no composer");
        check(rawFeed.Contains("&lt;b&gt;developers&lt;/b&gt;"), "Feed post text is HTML-escaped");
        var reportToken = Token(rawFeed);
        await client.PostAsync($"/feed/{CareerFixtureHandler.PostId}/report", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = reportToken, ["reason"] = "Made-up reason" }));
        await client.PostAsync($"/feed/{CareerFixtureHandler.PostId}/report", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = reportToken, ["reason"] = "Asks for a fee or payment", ["details"] = "Wants 500 pesos" }));
        check(fixture.FeedReports.Count == 1 && fixture.FeedReports[0] == "Asks for a fee or payment — Wants 500 pesos", "Reports accept only the listed reasons and pass on the details");
        using (var likeRequest = new HttpRequestMessage(HttpMethod.Post, $"/feed/{CareerFixtureHandler.PostId}/like") { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = reportToken }) })
        {
            likeRequest.Headers.Add("Accept", "application/json");
            var like = await (await client.SendAsync(likeRequest)).Content.ReadFromJsonAsync<JsonElement>();
            check(like.GetProperty("liked").GetBoolean() && like.GetProperty("likes").GetInt32() == 5, "Likes update in place through a JSON response");
        }
        var myProfile = WebUtility.HtmlDecode(await client.GetStringAsync("/portal/profile"));
        check(myProfile.Contains("Licenses & certifications") && myProfile.Contains("Azure Fundamentals") && myProfile.Contains("Course information is self-reported") && myProfile.Contains("Edit profile"),
            "Students see a professional profile with certifications and private registrar link");
        var chatState = await client.GetFromJsonAsync<JsonElement>("/portal/assistant/state");
        check(chatState.TryGetProperty("configured", out _) && chatState.GetProperty("messages").ValueKind == JsonValueKind.Array && !chatState.GetProperty("consent").GetBoolean(),
            "The cat chat window can load the signed-in user's conversation");
        check((await client.GetStringAsync("/portal/profile")).Contains("data-catchat-form") && !(await client.GetStringAsync("/portal/assistant")).Contains("data-catchat"),
            "Signed-in pages get the cat chat window, except the full-screen assistant page");
        var careerForm = await client.GetStringAsync("/portal/profile/edit");
        check(!careerForm.Contains("name=\"StudentIdNumber\"") && !careerForm.Contains("name=\"YearLevel\"") && !careerForm.Contains("name=\"Gwa\"") && careerForm.Contains("/portal/profile/career"), "Career edit excludes Student ID, year level and GWA inputs");
        var beforeLegacySave = fixture.Student;
        var legacySave = await client.PostAsync("/portal/profile", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(careerForm), ["StudentIdNumber"] = "22-QC12345", ["YearLevel"] = "4", ["Gwa"] = "1.00" }));
        check(legacySave.StatusCode == HttpStatusCode.Redirect && fixture.Student == beforeLegacySave, "Legacy profile post does not update registrar fields");
        var openForm = await client.GetAsync("/portal/profile/academic");
        check(openForm.StatusCode == HttpStatusCode.Redirect, "Legacy registrar form redirects to career profile");
        fixture.AcademicStatus = "Verified";
        check((await client.GetAsync("/portal/profile/academic")).StatusCode == HttpStatusCode.Redirect, "Verified accounts also avoid registrar form");
        fixture.AcademicStatus = "Not verified";
        var preview = await client.GetAsync("/portal/resume/preview");
        check(preview.StatusCode == HttpStatusCode.OK && preview.Content.Headers.ContentType?.MediaType == "application/pdf" && preview.Headers.CacheControl?.NoStore == true, "Private PDF preview is owner scoped and not cached");
        var archived=await client.GetAsync("/portal/resume/download");
        check(archived.StatusCode==HttpStatusCode.OK && archived.Content.Headers.ContentDisposition?.DispositionType=="attachment" && Encoding.UTF8.GetString(await archived.Content.ReadAsByteArrayAsync())=="%PDF fixture","Resume owner can download the privately archived original");
        check((await client.GetStringAsync("/portal/account")).Contains("Account settings") || (await client.GetStringAsync("/portal/account")).Contains("A profile that feels like you"),"Account details page renders");
        var accountSave=await Post("/portal/account",new(){["FirstName"]="Updated",["LastName"]="Learner",["Email"]="attacker@example.test",["Role"]="Admin"});
        check(accountSave.StatusCode==HttpStatusCode.Redirect && fixture.SavedAccount?.Email=="fixture@example.test" && fixture.SavedAccount?.Role==JobMatchAI.Domain.Enums.UserRole.Student,"Account edit cannot change the user's email or role");
        fixture.SkillRows=[new StudentSkillDto {Id=CareerFixtureHandler.ThreadId,StudentId=CareerFixtureHandler.StudentId,SkillId=CareerFixtureHandler.JobId,ProficiencyLevel=2}];
        var skillsPage = await client.GetStringAsync("/portal/skills");
        check(skillsPage.Contains("Skills catalog is currently empty") && skillsPage.Contains("topic=skills"), "Empty skills catalog offers a real placement support route");
        var supportSkills = await client.GetStringAsync("/portal/contact-placement?topic=skills");
        check(supportSkills.Contains("Request starter skills"), "Starter skills request prefills the authorized support form");
        var skillToken=Token(skillsPage);
        var editedSkill=await client.PostAsync("/portal/skills/"+CareerFixtureHandler.ThreadId+"/edit",new FormUrlEncodedContent(new Dictionary<string,string>{["_token"]=skillToken,["proficiencyLevel"]="4",["yearsOfExperience"]="2"}));
        check(editedSkill.StatusCode==HttpStatusCode.Redirect && fixture.SkillRows[0].ProficiencyLevel==4,"Owned skill can be updated");
        var invalidSkill=await client.PostAsync("/portal/skills/"+Guid.NewGuid()+"/remove",new FormUrlEncodedContent(new Dictionary<string,string>{["_token"]=skillToken}));
        check(invalidSkill.StatusCode==HttpStatusCode.Redirect && fixture.SkillRows.Count==1,"Student cannot remove an unowned skill");
        check((await client.GetAsync("/staff/reports.csv")).StatusCode==HttpStatusCode.Redirect,"Student cannot download staff recruitment report");
        var chatToken = Token(await client.GetStringAsync("/portal/assistant"));
        async Task<HttpResponseMessage> Chat(string consent)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/portal/assistant") { Content = JsonContent.Create(new { message = "Hello", consent }) };
            request.Headers.Add("X-CSRF-TOKEN", chatToken);
            request.Headers.Add("Accept", "application/json");
            return await client.SendAsync(request);
        }
        check((await Chat("")).StatusCode == HttpStatusCode.BadRequest, "Gemini requires explicit sharing consent");
        check((await Chat("1")).StatusCode == HttpStatusCode.OK, "C# chat sends a bounded conversation through the server-side provider client");
        fixture.ProviderUnavailable=true;
        var failedProvider=await Chat("1");
        var failure=await failedProvider.Content.ReadFromJsonAsync<JsonElement>();
        check(failedProvider.StatusCode==HttpStatusCode.ServiceUnavailable && failure.GetProperty("error_code").GetString()=="provider_unavailable","Gemini failure codes match the frontend error contract");
        fixture.ProviderUnavailable=false;
        for(var i=0;i<6;i++) { using var reply = await Chat("1"); if(reply.StatusCode != HttpStatusCode.OK) throw new Exception("Repeated chat fixture failed."); }
        var retained = await client.GetFromJsonAsync<JsonElement>("/portal/assistant/state");
        check(retained.GetProperty("messages").GetArrayLength() >= 14, "Session retains more than six chat exchanges for popup reopening");
        var chatHtml = await client.GetStringAsync("/portal/assistant");
        check(chatHtml.Contains("&lt;script&gt;fixture&lt;/script&gt;") && !chatHtml.Contains("<script>fixture</script>"), "Provider text is HTML-escaped when Razor renders history");
        using var clear = new HttpRequestMessage(HttpMethod.Delete, "/portal/assistant");
        clear.Headers.Add("X-CSRF-TOKEN", chatToken);
        check((await client.SendAsync(clear)).StatusCode == HttpStatusCode.Conflict && (await client.GetStringAsync("/portal/assistant")).Contains("&lt;script&gt;fixture"), "Manual reset is refused and history remains");
        check((await client.PostAsync("/logout", new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode == HttpStatusCode.BadRequest, "Logout is protected against CSRF");
        var logoutToken = Token(await client.GetStringAsync("/dashboard"));
        check((await client.PostAsync("/logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = logoutToken }))).StatusCode == HttpStatusCode.Redirect, "Explicit logout ends the session");
        check((await client.GetAsync("/dashboard")).StatusCode == HttpStatusCode.Redirect, "Signed-out sessions cannot view the workspace");
        async Task<string?> SignInReturningTo(string returnUrl)
        {
            var response = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(await client.GetStringAsync("/login")), ["Email"] = "fixture@example.test", ["Password"] = "FixturePass123!", ["ReturnUrl"] = returnUrl }));
            var location = response.Headers.Location?.OriginalString;
            await client.PostAsync("/logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(await client.GetStringAsync("/portal/account")) }));
            return location;
        }
        check(await SignInReturningTo("/feed") == "/feed" && await SignInReturningTo("https://evil.example/") == "/dashboard" && await SignInReturningTo("//evil.example") == "/dashboard",
            "Sign-in returns to the page that asked for it, and never to another site");
        var reg = await Post("/register", new()
        {
            ["FirstName"] = "Test",
            ["LastName"] = "Learner",
            ["Email"] = "fixture@example.test",
            ["Password"] = "FixturePass123!",
            ["ConfirmPassword"] = "FixturePass123!",
            ["Role"] = "4"
        });
        check(reg.StatusCode == HttpStatusCode.OK && fixture.Registrations == 0, "Registration cannot request an admin role through the frontend");
        var codeResponse=await client.PostAsync("/registration/code",new FormUrlEncodedContent(new Dictionary<string,string>{{"_token",Token(await client.GetStringAsync("/register"))},{"email","fixture@example.test"},{"privacyAccepted","true"}}));
        check(codeResponse.StatusCode==HttpStatusCode.OK && (await codeResponse.Content.ReadAsStringAsync()).Contains("one-time-code"),"Registration code response renders the next step without showing a code");
        var inlineCode = await client.PostAsync("/registration/code", new FormUrlEncodedContent(new Dictionary<string,string>{{"_token",Token(await client.GetStringAsync("/register"))},{"email","fixture@example.test"},{"privacyAccepted","true"},{"json","true"}}));
        check(inlineCode.StatusCode == HttpStatusCode.OK && (await inlineCode.Content.ReadAsStringAsync()).Contains("verificationId"), "Registration inline code request returns challenge ID without navigating");
        var registerValues=new Dictionary<string,string>{{"FirstName","Test"},{"LastName","Learner"},{"Email","fixture@example.test"},{"Password","FixturePass123!"},{"ConfirmPassword","FixturePass123!"},{"Role","1"},{"PrivacyAccepted","true"},{"VerificationId",new string('a',32)},{"VerificationCode","123456"}};
        var verifiedRegistration=await Post("/register",registerValues);
        check(verifiedRegistration.StatusCode==HttpStatusCode.Redirect && fixture.Registrations==1,"Verified registration sends code proof and privacy acknowledgement to the backend");
        check(verifiedRegistration.Headers.Location?.OriginalString == "/portal/profile-photo",
            "Verified registration opens optional profile photo setup");
        var photoToken = Token(await client.GetStringAsync("/portal/profile-photo"));
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jtxkAAAAASUVORK5CYII=");
        using (var photo = new MultipartFormDataContent())
        {
            photo.Add(new StringContent(photoToken), "_token");
            photo.Add(new ByteArrayContent(png), "photo", "avatar.png");
            check((await client.PostAsync("/portal/profile-photo", photo)).StatusCode == HttpStatusCode.Redirect,
                "Candidate can save a private profile photo");
        }
        using (var photo = new MultipartFormDataContent())
        {
            photo.Add(new StringContent(photoToken), "_token");
            photo.Add(new StringContent("<svg></svg>"), "photo", "fake.png");
            check((await client.PostAsync("/portal/profile-photo", photo)).StatusCode == HttpStatusCode.OK,
                "Renamed SVG is rejected");
        }
        using var ownedPhoto = await client.GetAsync("/portal/profile-photo/image");
        check(ownedPhoto.Content.Headers.ContentType?.MediaType == "image/png"
            && (await ownedPhoto.Content.ReadAsByteArrayAsync()).SequenceEqual(png),
            "Photo owner can retrieve the original image");
        using var anonymousPhotoClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        check((await anonymousPhotoClient.GetAsync("/portal/profile-photo/image")).StatusCode == HttpStatusCode.Redirect,
            "Anonymous users cannot retrieve profile photos");
        await client.PostAsync("/portal/profile-photo/remove", new FormUrlEncodedContent(new Dictionary<string,string>{{"_token",photoToken}}));
        check((await client.GetAsync("/portal/profile-photo/image")).StatusCode == HttpStatusCode.NotFound,
            "Candidate can remove their profile photo");
        var registrationLogoutToken=Token(await client.GetStringAsync("/dashboard"));await client.PostAsync("/logout",new FormUrlEncodedContent(new Dictionary<string,string>{{"_token",registrationLogoutToken}}));
        fixture.Role = "Employer";
        login = await Post("/login", new()
        {
            ["Email"] = "employer@example.test",
            ["Password"] = "FixturePass123!"
        });
        check(login.StatusCode == HttpStatusCode.Redirect, "Employer accounts can sign in through the same backend contract");
        check((await client.GetAsync("/portal/company")).StatusCode == HttpStatusCode.OK && (await client.GetAsync("/portal/manage-jobs")).StatusCode == HttpStatusCode.OK, "Employer company and job-management pages render");
        check((await client.GetAsync("/portal/resume")).StatusCode == HttpStatusCode.Redirect, "Employer accounts cannot use student-only resume tools");
        var company = await Post("/portal/company", new()
        {
            ["CompanyName"] = "Fixture Company",
            ["Industry"] = "Technology",
            ["Website"] = "https://example.com",
            ["UserId"] = Guid.NewGuid().ToString()
        });
        check(company.StatusCode == HttpStatusCode.Redirect && fixture.SavedCompany?.UserId == CareerFixtureHandler.UserId, "Company writes resolve ownership from the session");
        var deadlineDay = DateTime.UtcNow.AddHours(8).Date.AddDays(7);
        var listing = await Post("/portal/manage-jobs", new()
        {
            ["Title"] = "Junior Developer",
            ["Description"] = "Controlled test opportunity.",
            ["Requirements"] = "C#",
            ["Location"] = "Quezon City",
            ["EmploymentType"] = "1",
            ["EmployerId"] = Guid.NewGuid().ToString(),
            ["Deadline"] = deadlineDay.ToString("yyyy-MM-dd")
        });
        check(listing.StatusCode == HttpStatusCode.Redirect && fixture.SavedJob?.EmployerId == CareerFixtureHandler.EmployerId, "Job creation resolves the employer on the server");
        check(fixture.SavedJob?.Deadline == DateTime.SpecifyKind(deadlineDay.AddHours(15).AddMinutes(59).AddSeconds(59).AddTicks(9999999), DateTimeKind.Utc), "Employer form saves a Philippine-date deadline as its actual UTC closing time");
        fixture.Catalog = [new SkillDto { Id = CareerFixtureHandler.SqlSkillId, Name = "SQL", Category = JobMatchAI.Domain.Enums.Category.Technical }, new SkillDto { Id = CareerFixtureHandler.PythonSkillId, Name = "Python", Category = JobMatchAI.Domain.Enums.Category.Technical }];
        var jobsPage = await client.GetStringAsync("/portal/manage-jobs");
        check(jobsPage.Contains("name=\"RequiredSkillIds\"") && jobsPage.Contains("value=\"BSIT\""), "Vacancy form offers catalog skills and WCC programs as matching criteria");
        var criteriaForm = new List<KeyValuePair<string, string>>
        {
            new("_token", Token(jobsPage)), new("Title", "Data Assistant"), new("Description", "Controlled test opportunity."),
            new("Requirements", "Good written English"), new("Location", "Quezon City"), new("EmploymentType", "1"),
            new("RequiredSkillIds", CareerFixtureHandler.SqlSkillId.ToString()), new("RequiredSkillIds", CareerFixtureHandler.PythonSkillId.ToString()),
            new("Programs", "BSIT"), new("Programs", "BSBA"), new("OtherPrograms", "BS Data Science"), new("RequiredCertifications", "Azure Fundamentals")
        };
        var criteriaJob = await client.PostAsync("/portal/manage-jobs", new FormUrlEncodedContent(criteriaForm));
        check(criteriaJob.StatusCode == HttpStatusCode.Redirect
            && fixture.SavedJob?.Requirements == "Program: BSIT; BSBA; BS Data Science\nCertifications: Azure Fundamentals\nGood written English"
            && fixture.JobSkillRows.Select(link => link.SkillId).OrderBy(id => id).SequenceEqual(new[] { CareerFixtureHandler.SqlSkillId, CareerFixtureHandler.PythonSkillId }.OrderBy(id => id))
            && fixture.JobSkillRows.All(link => link.IsRequired),
            "New vacancy saves programs and certifications as matching criteria and attaches the required skills");
        var unknownSkill = new List<KeyValuePair<string, string>>(criteriaForm.Where(field => field.Key != "_token")) { new("_token", Token(await client.GetStringAsync("/portal/manage-jobs"))), new("RequiredSkillIds", Guid.NewGuid().ToString()) };
        fixture.SavedJob = null;
        check((await client.PostAsync("/portal/manage-jobs", new FormUrlEncodedContent(unknownSkill))).StatusCode == HttpStatusCode.Redirect && fixture.SavedJob == null,
            "A vacancy is not saved with a skill that is not in the catalog");
        var editPath="/portal/manage-jobs/"+CareerFixtureHandler.JobId+"/edit";
        check((await client.GetAsync(editPath)).StatusCode==HttpStatusCode.OK,"Employer job editor renders");
        var editorHtml = await client.GetStringAsync(editPath);
        check(Regex.IsMatch(editorHtml, "value=\"" + CareerFixtureHandler.SqlSkillId + "\"\\s+checked"), "Job editor shows the vacancy's current required skills");
        var narrowed = await client.PostAsync(editPath, new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("_token", Token(editorHtml)), new("Title", "Data Assistant"), new("EmploymentType", "1"), new("Description", "Controlled test opportunity."),
            new("Requirements", ""), new("Location", "Quezon City"), new("RequiredSkillIds", CareerFixtureHandler.SqlSkillId.ToString()), new("Programs", "BSIT")
        }));
        check(narrowed.StatusCode == HttpStatusCode.Redirect && fixture.SavedJob?.Requirements == "Program: BSIT"
            && fixture.JobSkillRows.Count == 1 && fixture.JobSkillRows[0].SkillId == CareerFixtureHandler.SqlSkillId,
            "Editing a vacancy updates its programs and removes unselected required skills");
        fixture.JobSkillRows.Clear();
        var editToken=Token(await client.GetStringAsync(editPath));
        var edit=await client.PostAsync(editPath,new FormUrlEncodedContent(new Dictionary<string,string>{["_token"]=editToken,["Title"]="Updated developer",["EmploymentType"]="1",["Description"]="Updated controlled opportunity",["Requirements"]="C#",["Location"]="Quezon City",["EmployerId"]=Guid.NewGuid().ToString()}));
        check(edit.StatusCode==HttpStatusCode.Redirect && fixture.SavedJob?.EmployerId==CareerFixtureHandler.EmployerId && fixture.SavedJob?.Title=="Updated developer","Job edit uses the authenticated employer's ownership");
        var other=await client.PostAsync("/portal/manage-jobs/"+Guid.NewGuid()+"/edit",new FormUrlEncodedContent(new Dictionary<string,string>{["_token"]=editToken,["Title"]="Foreign edit",["Description"]="Invalid",["Requirements"]="C#",["Location"]="QC"}));
        check(other.StatusCode==HttpStatusCode.Redirect && fixture.SavedJob?.Title=="Updated developer","Employer cannot edit a foreign listing");
        var invalidCreate=await Post("/portal/manage-jobs",new(){["Title"]="",["Description"]="Keep this vacancy draft",["Requirements"]="C#",["Location"]="QC",["EmploymentType"]="1"});
        check(invalidCreate.StatusCode==HttpStatusCode.Redirect && (await client.GetStringAsync("/portal/manage-jobs")).Contains("Keep this vacancy draft"),"Invalid job creation preserves the employer's draft");
        check((await client.GetAsync("/portal/placements")).StatusCode==HttpStatusCode.OK,"Employer can review role-filtered hiring outcomes");
        var statusToken = Token(await client.GetStringAsync("/portal/manage-jobs"));
        var foreign = await client.PostAsync($"/portal/manage-jobs/{Guid.NewGuid()}/close", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = statusToken }));
        check(fixture.StatusChanges == 0 && (foreign.StatusCode == HttpStatusCode.Forbidden || foreign.StatusCode == HttpStatusCode.Redirect), "An employer cannot change another employer's listing");
        var own = await client.PostAsync($"/portal/manage-jobs/{CareerFixtureHandler.JobId}/close", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = statusToken }));
        check(own.StatusCode == HttpStatusCode.Redirect && fixture.StatusChanges == 1, "An employer can close an owned listing");
        foreach (var path in new[] { "/portal/applications", "/portal/inbox", "/portal/contact-placement", "/portal/inbox/" + CareerFixtureHandler.ThreadId })
            check((await client.GetAsync(path)).StatusCode == HttpStatusCode.OK, "Recruitment Razor page renders: " + path);
        check((await client.GetStringAsync("/portal/inbox/" + CareerFixtureHandler.ThreadId)).Contains("&lt;script&gt;message&lt;/script&gt;"), "Human inbox content is escaped by Razor");
        check((await client.GetAsync("/staff")).StatusCode == HttpStatusCode.Redirect, "Employer cannot access staff workspace");
        check((await client.GetAsync("/staff/skills")).StatusCode == HttpStatusCode.Redirect, "Employer cannot manage the skills catalog");
        var employerFeed = await client.GetStringAsync("/feed");
        check(employerFeed.Contains("Share a hiring update") && employerFeed.Contains("Attach a vacancy"), "Verified employers get a composer that can attach their published vacancy");
        await client.PostAsync("/feed", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(employerFeed), ["body"] = "Now hiring interns", ["jobId"] = CareerFixtureHandler.JobId.ToString() }));
        check(fixture.FeedPosts.SequenceEqual(["Now hiring interns"]), "Employer posts reach the career service");
        var applicant = WebUtility.HtmlDecode(await client.GetStringAsync("/portal/candidates/" + CareerFixtureHandler.UserId));
        check(applicant.Contains("Applied to your vacancies") && applicant.Contains("Fixture Developer") && !applicant.Contains("GWA") && !applicant.Contains("Edit profile"),
            "Employers see an applicant's profile read-only, without GWA, with the applications to their vacancies");
        var support = await Post("/portal/contact-placement", new()
        {
            ["Subject"] = "Interview support",
            ["Message"] = "Please help with interview preparation.",
            ["AiExcerpt"] = "Selected private context",
            ["ShareAiExcerpt"] = "false"
        });
        check(support.StatusCode == HttpStatusCode.OK && fixture.SupportWrites == 0, "Support form rejects AI excerpt without sharing consent");
        support = await Post("/portal/contact-placement", new()
        {
            ["Subject"] = "Interview support",
            ["Message"] = "Please help with interview preparation.",
            ["AiExcerpt"] = "Selected private context",
            ["ShareAiExcerpt"] = "true"
        });
        check(support.StatusCode == HttpStatusCode.Redirect && fixture.SupportWrites == 1, "Support form forwards explicitly selected context");
        fixture.Role = "Alumni";
        await Post("/login", new()
        {
            ["Email"] = "alumni@example.test",
            ["Password"] = "FixturePass123!"
        });
        check((await client.GetAsync("/portal/alumni")).StatusCode == HttpStatusCode.OK, "Alumni career profile Razor page renders");
        check((await client.GetAsync("/portal/alumni-resume")).StatusCode == HttpStatusCode.OK, "Alumni resume Razor page renders");
        var alumniSave = await Post("/portal/alumni", new()
        {
            ["Program"] = "BSIT",
            ["GraduationYear"] = "2025",
            ["SkillsSummary"] = "C# and SQL",
            ["UserId"] = Guid.NewGuid().ToString()
        });
        check(alumniSave.StatusCode == HttpStatusCode.Redirect && fixture.SavedAlumni is { GraduationYear: 2025 } savedAlumni && savedAlumni.UserId == CareerFixtureHandler.UserId, "Alumni save uses the year and authenticated owner identity");
        check((await client.GetAsync("/portal/employment")).StatusCode==HttpStatusCode.OK,"Alumni employment history form renders");
        var employment=await Post("/portal/employment",new(){["CompanyName"]="Fixture Co",["Position"]="Developer",["StartDate"]="2025-01-01",["IsCurrent"]="true",["AlumniId"]=Guid.NewGuid().ToString()});
        check(employment.StatusCode==HttpStatusCode.Redirect && fixture.HistoryRows.Count==1 && fixture.HistoryRows[0].AlumniId==CareerFixtureHandler.StudentId,"Alumni employment save resolves its owner on the server");
        var unownedHistory=await Post("/portal/employment",new(){["Id"]=Guid.NewGuid().ToString(),["CompanyName"]="Foreign Co",["Position"]="Developer",["StartDate"]="2025-01-01"});
        check(unownedHistory.StatusCode==HttpStatusCode.Redirect && fixture.HistoryRows.Count==1,"Alumni cannot edit another account's employment record");
        var token = Token(await client.GetStringAsync("/jobs/" + CareerFixtureHandler.JobId));
        var apply = await client.PostAsync("/portal/applications/" + CareerFixtureHandler.JobId, new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = token, ["coverNote"] = "I would like to apply for this opportunity.", ["shareResumeText"] = "true" }));
        check(apply.StatusCode == HttpStatusCode.Redirect && fixture.ApplicationWrites == 1 && fixture.SawResumeConsent, "Application forwards explicit resume-sharing choice");
        fixture.RejectApplication = true;
        var declined = await client.PostAsync("/portal/applications/" + CareerFixtureHandler.JobId, new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(await client.GetStringAsync("/jobs/" + CareerFixtureHandler.JobId)), ["coverNote"] = "Keep this application note after a failed save." }));
        var rejectedPage = await client.GetStringAsync(declined.Headers.Location!);
        check(rejectedPage.Contains("Complete your candidate profile before applying.") && rejectedPage.Contains("Keep this application note after a failed save."), "Failed application retains its draft and displays the specific actionable validation message");
        fixture.RejectApplication = false;
        fixture.Role = "PlacementOfficer";
        await Post("/login", new()
        {
            ["Email"] = "placement@example.test",
            ["Password"] = "FixturePass123!"
        });
        check((await client.GetAsync("/dashboard")).Headers.Location?.OriginalString == "/staff", "Staff login routes dashboard to operations workspace");
        check((await client.GetStringAsync("/staff")).Contains("Fixture Company"), "Staff dashboard renders actual-shaped company review records");
        check((await client.GetAsync("/staff/users")).StatusCode == HttpStatusCode.Redirect, "Placement Officer cannot open admin-only account management");
        check((await client.GetAsync("/staff/reports")).StatusCode==HttpStatusCode.OK,"Placement Officer can view recruitment reports");
        check((await client.GetAsync("/staff/activity")).StatusCode==HttpStatusCode.OK,"Placement Officer can review recent activity");
        var moderation = await client.GetStringAsync("/staff/feed");
        check(moderation.Contains("Asks for a fee or payment") && moderation.Contains("Hide post") && moderation.Contains("Dismiss"), "Placement Office sees the feed report queue with hide and dismiss actions");
        fixture.Catalog = [];
        var rosterPage = await client.GetStringAsync("/staff/academic-records");
        check(rosterPage.Contains("Upload the roster") && rosterPage.Contains("80") && rosterPage.Contains("Download template"), "Placement Office sees the registrar roster summary and upload form");
        using (var rosterForm = new MultipartFormDataContent())
        {
            rosterForm.Add(new StringContent(Token(rosterPage)), "_token");
            rosterForm.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("Student ID,First name,Last name,Program\n")), "file", "roster.csv");
            var uploaded = await client.PostAsync("/staff/academic-records", rosterForm);
            var afterUpload = WebUtility.HtmlDecode(await client.GetStringAsync("/staff/academic-records"));
            check(uploaded.StatusCode == HttpStatusCode.Redirect && afterUpload.Contains("118 added") && afterUpload.Contains("Line 7"), "Roster upload reports added rows and the lines to fix");
        }
        var samplePage = WebUtility.HtmlDecode(await client.GetStringAsync("/staff/sample-data"));
        check(samplePage.Contains("Add sample data") && samplePage.Contains("@sample.wcc-jobmatch.test") && !samplePage.Contains("Password for"), "Staff can add sample data and see how it is marked, without the password on screen");
        var catalogPage = await client.GetStringAsync("/staff/skills");
        check(catalogPage.Contains("The catalog is empty"), "Skills catalog page explains an empty catalog to staff");
        var starter = await client.PostAsync("/staff/skills/starter", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(catalogPage) }));
        check(starter.StatusCode == HttpStatusCode.Redirect && fixture.Catalog.Count == JobMatchAI.Web.Models.StarterSkills.All.Count, "Placement Officer can add the starter skills catalog");
        await client.PostAsync("/staff/skills/starter", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = Token(await client.GetStringAsync("/staff/skills")) }));
        check(fixture.Catalog.Count == JobMatchAI.Web.Models.StarterSkills.All.Count, "Adding starter skills again does not duplicate catalog entries");
        fixture.CsvInjection=true;
        var report=await client.GetAsync("/staff/reports.csv");var csvText=await report.Content.ReadAsStringAsync();
        check(report.StatusCode==HttpStatusCode.OK && csvText.Contains("'@COMMAND") && csvText.Contains("\r\n"),"Report export neutralizes spreadsheet formulas and writes real CSV rows");
        fixture.CsvInjection=false;
        fixture.Role = "Admin";
        await Post("/login", new()
        {
            ["Email"] = "admin@example.test",
            ["Password"] = "FixturePass123!"
        });
        check((await client.GetStringAsync("/staff/users")).Contains("Fixture Admin"), "Administrator account-management page renders");
        check((await client.GetAsync("/staff/alumni")).StatusCode==HttpStatusCode.OK,"Administrator can review alumni directory");
        fixture.MalformedMe = true;
        check((await client.GetAsync("/portal/assistant")).StatusCode == HttpStatusCode.Redirect, "Incomplete account verification cannot keep a privileged frontend session");
        fixture.MalformedMe = false;
        await Post("/login", new()
        {
            ["Email"] = "admin@example.test",
            ["Password"] = "FixturePass123!"
        });
        fixture.Inactive = true;
        check((await client.GetAsync("/portal/assistant")).StatusCode == HttpStatusCode.Redirect, "Inactive backend account loses frontend chat session");
        fixture.Inactive = false;
        fixture.Offline = true;
        check((await client.GetStringAsync("/jobs")).Contains("career service is unavailable"), "API outages show an actionable message instead of fabricated jobs");
        check((await client.GetAsync("/unknown-route")).StatusCode == HttpStatusCode.NotFound, "Unknown routes return 404");
        if(Directory.Exists(privateData))Directory.Delete(privateData,true);
    }
}
sealed class FixtureFactory(CareerFixtureHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => name == "Remotive" ? new HttpClient(new ExternalFixtureHandler()) : new HttpClient(handler, false) { BaseAddress = new Uri("https://fixture.invalid/") };
}
sealed class CareerFixtureHandler : HttpMessageHandler
{
    public static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111"), StudentId = Guid.Parse("22222222-2222-2222-2222-222222222222"), JobId = Guid.Parse("33333333-3333-3333-3333-333333333333"), EmployerId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    public static readonly Guid ThreadId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    public UserDto? SavedAccount;public bool CsvInjection,ProviderUnavailable;public List<StudentSkillDto> SkillRows=[];public List<EmploymentHistoryDto> HistoryRows=[];
    public int SupportWrites, ApplicationWrites; public bool SawResumeConsent, Inactive, MalformedMe, RejectApplication; public AlumniDto? SavedAlumni;
    public static readonly Guid SqlSkillId = Guid.Parse("66666666-6666-6666-6666-666666666666"), PythonSkillId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    public List<SkillDto> Catalog = [];
    public static readonly Guid PostId = Guid.Parse("88888888-8888-8888-8888-888888888888");
    public List<string> FeedPosts = [], FeedReports = [];
    public List<JobSkillDto> JobSkillRows = [];
    public string Role = "Student"; public string AcademicStatus = "Not verified"; public int PasswordResets; public EmployerDto? SavedCompany; public JobPostingDto? SavedJob; public int StatusChanges; public StudentDto? Student; public int Uploads; public int Registrations; public bool Offline;
    static HttpResponseMessage Response(HttpStatusCode status, object? body = null) => new(status) { Content = JsonContent.Create(body ?? new { }) };
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Offline)
            throw new HttpRequestException("Fixture API offline");
        var path = request.RequestUri!.AbsolutePath;
        if(path.Contains(":generateContent") && ProviderUnavailable)return Response(HttpStatusCode.ServiceUnavailable);
        if (path.Contains(":generateContent"))
            return Response(HttpStatusCode.OK, new
            {
                candidates = new[] { new { content = new { parts = new[] { new { text = "<script>fixture</script>" } } } } }
            });
        if(path=="/api/Auth/registration-code") return Response(HttpStatusCode.OK,new {verificationId=new string('a',32)});
        if(path=="/api/Auth/password-reset-code") return Response(HttpStatusCode.OK,new {verificationId=new string('a',32)});
        if(path=="/api/Auth/reset-password") { PasswordResets++; return Response(HttpStatusCode.NoContent); }
        if (path is "/api/Auth/login" or "/api/Auth/register")
        {
            if (path.EndsWith("register"))
                Registrations++;
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (body.GetProperty("password").GetString() != "FixturePass123!")
                return Response(HttpStatusCode.Unauthorized);
            return Response(HttpStatusCode.OK, new
            {
                userId = UserId,
                fullName = "Test Learner",
                email = "fixture@example.test",
                role = Role,
                token = "fixture-session-token",
                expiresAt = DateTime.UtcNow.AddMinutes(30)
            });
        }
        if (path == "/api/JobPostings/active")
            return Response(HttpStatusCode.OK, new[] { new JobPostingDto { Id = JobId, EmployerId = EmployerId, Title = "Fixture Developer", Location = "Quezon City", Description = "Controlled test data.", Requirements = "C# basics", IsActive = true } });
        if (path == "/api/JobPostings/" + JobId && request.Method==HttpMethod.Get)
            return Response(HttpStatusCode.OK, new JobPostingDto { Id = JobId, EmployerId = EmployerId, Title = "Fixture Developer", Description = "Controlled test data.", Requirements = "C# basics", Location = "Quezon City" });
        if (path == "/api/jobboard")
            return Response(HttpStatusCode.OK, new[] { new JobBoardItem(new JobPostingDto { Id = JobId, EmployerId = EmployerId, Title = "Fixture Developer", Location = "Quezon City", Description = "Controlled test data.", Requirements = "Program: BSIT\nC# basics", IsActive = true, PostedDate = DateTime.UtcNow.AddDays(-2), MinSalary = 20000, MaxSalary = 25000, SalaryPeriod = "Monthly" }, "Fixture Employer", "Technology", [new SkillRef(SqlSkillId, "SQL"), new SkillRef(PythonSkillId, "Python")]) });
        if (path == "/api/Skills" && request.Method == HttpMethod.Get)
            return Response(HttpStatusCode.OK, Catalog);
        if (path == "/api/JobSkills/job/" + JobId && request.Method == HttpMethod.Get)
            return Response(HttpStatusCode.OK, JobSkillRows);
        if (request.Headers.Authorization?.Parameter != "fixture-session-token")
            return Response(HttpStatusCode.Unauthorized);
        if (path == "/api/Resume/review") return Response(HttpStatusCode.OK, new { text = "Skills\nC#\nCertifications\nAzure Fundamentals" });
        if (path == "/api/Alumni/user/" + UserId)
            return Response(SavedAlumni == null ? HttpStatusCode.NotFound : HttpStatusCode.OK, SavedAlumni);
        if (path == "/api/Alumni" && request.Method == HttpMethod.Post)
        {
            SavedAlumni = (await request.Content!.ReadFromJsonAsync<AlumniDto>(cancellationToken))! with {Id=StudentId};
            return Response(HttpStatusCode.Created, SavedAlumni);
        }
        if (path == "/api/workflow/alumni/resume")
            return Response(HttpStatusCode.OK, new AlumniResumeModel(null, null));
        if (path == "/api/workflow/applications")
            return Response(HttpStatusCode.OK, new[] { new ApplicationRow(JobId, JobId, "Fixture Developer", CsvInjection?"@COMMAND":"Fixture Candidate", "Application note", "Submitted", DateTime.UtcNow, DateTime.UtcNow, ThreadId) });
        if (path == "/api/workflow/applications/" + JobId)
        {
            if (RejectApplication)
                return Response(HttpStatusCode.Conflict, new
                {
                    message = "Complete your candidate profile before applying."
                });
            ApplicationWrites++;
            var value = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            SawResumeConsent = value.GetProperty("shareResumeText").GetBoolean();
            return Response(HttpStatusCode.OK, new
            {
                id = JobId
            });
        }
        var conversation = new ConversationRow(ThreadId, UserId, null, null, "Fixture support", "Support", "Open", DateTime.UtcNow);
        if (path == "/api/workflow/inbox")
            return Response(HttpStatusCode.OK, new[] { conversation });
        if (path == "/api/workflow/inbox/" + ThreadId)
            return Response(HttpStatusCode.OK, new ThreadModel(conversation, [new MessageRow(JobId, ThreadId, UserId, "Fixture Candidate", "<script>message</script>", DateTime.UtcNow)]));
        if (path == "/api/workflow/support")
        {
            SupportWrites++;
            return Response(HttpStatusCode.OK, new
            {
                id = ThreadId
            });
        }
        if (path == "/api/workflow/staff")
            return Response(HttpStatusCode.OK, new StaffModel { Users = 5, Applications = 2, Employers = [new StaffCompany(EmployerId, "Fixture Company", "Technology", false)], Jobs = [new StaffJob(JobId, "Fixture Developer", EmployerId, "Fixture Company", true, false)] });
        if (path == "/api/Users")
            return Response(HttpStatusCode.OK, new[] { new UserDto { Id = UserId, FirstName = "Fixture", LastName = "Admin", Email = "admin@example.test", Role = JobMatchAI.Domain.Enums.UserRole.Admin, IsActive = true } });
        if(path=="/api/Users/me" && request.Method==HttpMethod.Put){SavedAccount=await request.Content!.ReadFromJsonAsync<UserDto>(cancellationToken);return Response(HttpStatusCode.NoContent);}
        if(path=="/api/StudentSkills/student/"+StudentId)return Response(HttpStatusCode.OK,SkillRows);
        if(path=="/api/StudentSkills/"+ThreadId && request.Method==HttpMethod.Put){var value=await request.Content!.ReadFromJsonAsync<StudentSkillDto>(cancellationToken);SkillRows=[value!];return Response(HttpStatusCode.NoContent);}
        if(path=="/api/EmploymentHistories/alumni/"+StudentId && request.Method==HttpMethod.Post){var value=await request.Content!.ReadFromJsonAsync<EmploymentHistoryDto>(cancellationToken);HistoryRows.Add(value!);return Response(HttpStatusCode.Created,value);}
        if(path=="/api/EmploymentHistories/alumni/"+StudentId)return Response(HttpStatusCode.OK,HistoryRows);
        if(path=="/api/Alumni")return Response(HttpStatusCode.OK,SavedAlumni==null?Array.Empty<AlumniDto>():new[]{SavedAlumni});
        if(path=="/api/JobPostings/"+JobId && request.Method==HttpMethod.Put){SavedJob=await request.Content!.ReadFromJsonAsync<JobPostingDto>(cancellationToken);return Response(HttpStatusCode.NoContent);}
        if (path == "/api/Users/me" && MalformedMe)
            return Response(HttpStatusCode.OK, new
            {
            });
        if (path == "/api/Users/me")
            return Response(HttpStatusCode.OK, new
            {
                id = UserId,
                firstName="Fixture",lastName="Learner",email="fixture@example.test",
                isActive = !Inactive,
                role = Role
            });
        if (path == "/api/JobPostings/employer/" + EmployerId)
            return Response(HttpStatusCode.OK, new[] { new JobPostingDto { Id = JobId, EmployerId = EmployerId, Title = "Owned listing" } });
        if (path == "/api/JobPostings" && request.Method == HttpMethod.Post)
        {
            SavedJob = (await request.Content!.ReadFromJsonAsync<JobPostingDto>(cancellationToken))! with { Id = JobId };
            return Response(HttpStatusCode.Created, SavedJob);
        }
        if (path == "/api/Skills" && request.Method == HttpMethod.Post)
        {
            var skill = (await request.Content!.ReadFromJsonAsync<SkillDto>(cancellationToken))! with { Id = Guid.NewGuid() };
            Catalog.Add(skill);
            return Response(HttpStatusCode.Created, skill);
        }
        if (path == "/api/JobSkills/job/" + JobId && request.Method == HttpMethod.Post)
        {
            var link = (await request.Content!.ReadFromJsonAsync<JobSkillDto>(cancellationToken))! with { Id = Guid.NewGuid(), JobPostingId = JobId };
            JobSkillRows.Add(link);
            return Response(HttpStatusCode.Created, link);
        }
        if (path.StartsWith("/api/JobSkills/") && request.Method == HttpMethod.Delete)
        {
            JobSkillRows.RemoveAll(link => path.EndsWith(link.Id.ToString()));
            return Response(HttpStatusCode.NoContent);
        }
        if (request.Method == HttpMethod.Patch && path == $"/api/JobPostings/{JobId}/close")
        {
            StatusChanges++;
            return Response(HttpStatusCode.NoContent);
        }
        if (path == "/api/Employers/" + EmployerId && request.Method == HttpMethod.Put)
        {
            SavedCompany = await request.Content!.ReadFromJsonAsync<EmployerDto>(cancellationToken);
            return Response(HttpStatusCode.NoContent);
        }
        if (path == "/api/Students/user/" + UserId)
            return Response(Student == null ? HttpStatusCode.NotFound : HttpStatusCode.OK, Student);
        if (path == "/api/sample-data" && request.Method == HttpMethod.Get)
            return Response(HttpStatusCode.OK, new { present = false, accounts = 0, companies = 0, vacancies = 0, posts = 0, applications = 0 });
        if (path == "/api/academic-records/me")
            return Response(HttpStatusCode.OK, new { status = AcademicStatus });
        if (path == "/api/academic-records/summary")
            return Response(HttpStatusCode.OK, new RosterSummary(120, 30, DateTime.UtcNow.AddDays(-1), 80, 10, 25, 5));
        if (path == "/api/academic-records/import" && request.Method == HttpMethod.Post)
            return Response(HttpStatusCode.OK, new RosterImportResult(118, 0, 2, ["Line 7: Student ID \"7\" must look like 22-QC12345."], 3));
        if (path == "/api/Students/career-profile" && request.Method == HttpMethod.Post)
        {
            var data = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var program = data.GetProperty("program").GetString() ?? "";
            Student ??= new StudentDto { Id = StudentId, UserId = UserId, StudentIdNumber = "CAREER-FIXTURE", Program = "" };
            if (program.Length > 0) Student = Student with { Program = program };
            return Response(HttpStatusCode.OK, new { id = StudentId });
        }
        if (path == "/api/Students" && request.Method == HttpMethod.Post)
        {
            Student = (await request.Content!.ReadFromJsonAsync<StudentDto>(cancellationToken))! with
            {
                Id = StudentId
            };
            return Response(HttpStatusCode.Created, Student);
        }
        if (path == $"/api/Students/{StudentId}/upload-resume")
        {
            Uploads++;
            return Response(HttpStatusCode.OK, new
            {
                message = "Fixture extraction"
            });
        }
        if (path == "/api/Match/ranked")
            return Response(HttpStatusCode.OK, new[]
            {
                new RankedMatch(JobId, "Fixture Developer", "Fixture Employer", "Quezon City", JobMatchAI.Domain.Enums.EmploymentType.FullTime, DateTime.UtcNow.AddDays(-2), null,
                    new XaiExplanation { MatchScore = 82, HasCriteria = true, Summary = "Fixture summary.", Strengths = ["SQL"], Weaknesses = ["Python"],
                        FeatureContributions = [new FeatureContribution { FeatureName = "Required skills", Importance = 0.5, Value = 25, HumanReadableImpact = "Recorded 1 of 2 required." }] }),
                new RankedMatch(Guid.NewGuid(), "Unscored Assistant", "Fixture Employer", "Makati", JobMatchAI.Domain.Enums.EmploymentType.PartTime, DateTime.UtcNow, null,
                    new XaiExplanation { HasCriteria = false, Summary = "No criteria." })
            });
        if (path == "/api/feed" && request.Method == HttpMethod.Get)
            return Response(HttpStatusCode.OK, new[] { new FeedPostView(PostId, EmployerId, "Fixture Employer", false, "Technology", "We're hiring <b>developers</b>!", DateTime.UtcNow.AddHours(-3), 4, false, false, false,
                new FeedJobView(JobId, "Fixture Developer", "Quezon City", JobMatchAI.Domain.Enums.EmploymentType.FullTime), 1,
                [new FeedCommentView(Guid.NewGuid(), "Fixture Candidate", "Is this open to OJT?", DateTime.UtcNow.AddHours(-1), false)]) });
        if (path == "/api/feed" && request.Method == HttpMethod.Post)
        {
            FeedPosts.Add((await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("body").GetString()!);
            return Response(HttpStatusCode.OK, new { id = PostId });
        }
        if (path == "/api/feed/companies")
            return Response(HttpStatusCode.OK, new[] { new FeedCompanyView(EmployerId, "Fixture Employer", "Technology", 1, false) });
        if (path == $"/api/feed/{PostId}/report")
        {
            FeedReports.Add((await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("reason").GetString()!);
            return Response(HttpStatusCode.OK, new { id = Guid.NewGuid() });
        }
        if (path == $"/api/feed/{PostId}/like")
            return Response(HttpStatusCode.OK, new { liked = true, likes = 5 });
        if (path == "/api/feed/reports")
            return Response(HttpStatusCode.OK, new[] { new FeedReportView(Guid.NewGuid(), PostId, null, "Asks for a fee or payment", DateTime.UtcNow, "Fixture Employer", "We're hiring developers!", false) });
        if (path == "/api/workflow/employer/status")
            return Response(HttpStatusCode.OK, new EmployerStatus(true, [JobId]));
        if (path == $"/api/workflow/candidates/{UserId}/profile")
            return Response(HttpStatusCode.OK, new CandidateProfileView(UserId, "Test Learner", "Student", "BSIT", "Graduating student · World Citi Colleges", null, "Graduating", 2027,
                Role == "Student" ? 1.75m : null, [new CandidateSkillView("SQL", 2, 3)], [new CandidateCertificationView("Azure Fundamentals", "Microsoft", new DateTime(2026, 1, 10), null)], [], true,
                Role == "Employer" ? [new CandidateApplicationView(JobId, "Fixture Developer", "Submitted", DateTime.UtcNow)] : []));
        if (path.StartsWith("/api/Employers/"))
            return Response(HttpStatusCode.OK, new EmployerDto { Id = EmployerId, CompanyName = "Fixture Employer", Industry = "Technology" });
        if (path.Contains("/student/"))
            return Response(HttpStatusCode.OK, Array.Empty<object>());
        return Response(HttpStatusCode.NotFound);
    }
}
