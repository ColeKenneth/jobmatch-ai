using Microsoft.AspNetCore.DataProtection;
using System.Security.Claims;
using System.Threading.RateLimiting;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
if (args.Contains("--check-gemini") && !builder.Environment.IsDevelopment())
    builder.Configuration.AddUserSecrets<WebAssemblyMarker>(optional: true).AddEnvironmentVariables();
var azure = builder.Configuration["JobMatch:Azure"] == "true";
if (azure) builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 32L * 1024 * 1024);
var autoDemo = builder.Configuration["JobMatch:AutoDemo"] == "true";
if (azure && autoDemo) throw new InvalidOperationException("Demo mode is disabled on Azure.");
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddAntiforgery(o => { if (autoDemo) o.Cookie.Name = "JobMatch.Defense.Antiforgery"; o.FormFieldName = "_token"; o.HeaderName = "X-CSRF-TOKEN"; });
builder.Services.AddHttpContextAccessor();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(o => { if (autoDemo) o.Cookie.Name = "JobMatch.Defense.Session"; o.IdleTimeout = TimeSpan.FromHours(1); o.Cookie.HttpOnly = true; o.Cookie.IsEssential = true; o.Cookie.SameSite = SameSiteMode.Lax; });
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.LoginPath = "/login";
    o.AccessDeniedPath = "/access-denied";
    o.Cookie.Name = autoDemo ? "JobMatch.Defense.Auth" : "JobMatch.CSharp";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = azure ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    o.SlidingExpiration = false;
    o.Events.OnValidatePrincipal = async context =>
    {
        async Task Reject()
        {
            context.RejectPrincipal();
            context.HttpContext.Session.Clear();
            await context.HttpContext.SignOutAsync();
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/Users/me");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", context.Properties.GetTokenValue("access_token"));
            using var response = await context.HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("CareerApi").SendAsync(request, context.HttpContext.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                await Reject();
                return;
            }
            using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var account = body.RootElement;
            if (account.ValueKind != System.Text.Json.JsonValueKind.Object ||
                !account.TryGetProperty("isActive", out var active) || active.ValueKind != System.Text.Json.JsonValueKind.True ||
                !account.TryGetProperty("id", out var identity) || identity.ValueKind != System.Text.Json.JsonValueKind.String ||
                !Guid.TryParse(identity.GetString(), out var id) || id.ToString() != context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ||
                !account.TryGetProperty("role", out var role))
            {
                await Reject();
                return;
            }
            var roleName = role.ValueKind == System.Text.Json.JsonValueKind.Number && role.TryGetInt32(out var numericRole)
                ? ((JobMatchAI.Domain.Enums.UserRole)numericRole).ToString()
                : role.ValueKind == System.Text.Json.JsonValueKind.String ? role.GetString() : null;
            if (!Enum.TryParse<JobMatchAI.Domain.Enums.UserRole>(roleName, out var parsedRole) || !Enum.IsDefined(parsedRole) || !context.Principal!.IsInRole(parsedRole.ToString()))
                await Reject();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            await Reject();
        }
    };
    o.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Headers.Accept.Any(v => v?.Contains("application/json") == true))
            context.Response.StatusCode = 401;
        else
            context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.AddTransient<ForwardClientAddress>();
builder.Services.AddHttpClient("CareerApi", c =>
{
    var configured = builder.Configuration["Backend:BaseUrl"] ?? "https://localhost:7234/";
    if (!Uri.TryCreate(configured.TrimEnd('/') + "/", UriKind.Absolute, out var address) ||
        (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps) || !string.IsNullOrEmpty(address.UserInfo) || !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment))
        throw new InvalidOperationException("Backend:BaseUrl must be an absolute HTTP(S) service URL without credentials, query or fragment.");
    c.BaseAddress = address;
    c.Timeout = TimeSpan.FromSeconds(12);
}).AddHttpMessageHandler<ForwardClientAddress>();
builder.Services.AddHttpClient("Gemini", c => { c.Timeout = TimeSpan.FromSeconds(35); c.MaxResponseContentBufferSize = 1024 * 1024; });
builder.Services.AddHttpClient("Remotive", client => { client.Timeout = TimeSpan.FromSeconds(8); client.MaxResponseContentBufferSize = 4 * 1024 * 1024; });
builder.Services.AddSingleton<ExternalJobs>();
builder.Services.AddSingleton<ExternalApplicationPlans>();
builder.Services.AddScoped<CareerApi>();
var protection = builder.Services.AddDataProtection().SetApplicationName(autoDemo ? "WCC.JobMatch.Defense" : "WCC.JobMatch.CSharp");
if (azure) protection.PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Configuration["Data:Directory"]!, "DataProtection-Keys")));
builder.Services.AddScoped<PrivateResumeStore>();
builder.Services.AddScoped<PrivateProfilePhotos>();
builder.Services.AddScoped<GeminiService>();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("chat", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "guest",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
// Behind the public test tunnel every request arrives from this computer (loopback). Take the visitor's real
// address from X-Forwarded-For only in that case (the default trusted proxies are loopback addresses), so each
// tester gets their own rate limit and nobody can fake an address from outside.
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | (azure ? Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto : Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.None),
    ForwardLimit = 1
});
app.UseExceptionHandler("/error");
if (!app.Environment.IsDevelopment()) { app.UseHsts(); app.UseHttpsRedirection(); }
app.Use(async (context,next) =>
{
    context.Response.Headers["X-Content-Type-Options"]="nosniff";
    context.Response.Headers["Referrer-Policy"]="strict-origin-when-cross-origin";
    context.Response.Headers["X-Frame-Options"]="SAMEORIGIN";
    context.Response.Headers["Permissions-Policy"]="camera=(), microphone=(), geolocation=(), payment=()";
    if(context.Request.Path.StartsWithSegments("/portal") || context.Request.Path.StartsWithSegments("/register") || context.Request.Path.StartsWithSegments("/login") || context.Request.Path.StartsWithSegments("/registration") || context.Request.Path.StartsWithSegments("/forgot-password") || context.Request.Path.StartsWithSegments("/staff")) context.Response.Headers.CacheControl="no-store";
    await next();
});
if (azure) app.Use(async (context, next) => { if (context.Request.Path.StartsWithSegments("/staff/sample-data")) { context.Response.StatusCode = 404; return; } await next(); });
app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapGet("/health", (GeminiService gemini) => Results.Ok(new { app = "JobMatch.CSharp", version = "2026.11.roles2", instance = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(app.Environment.ContentRootPath).ToUpperInvariant()))).ToLowerInvariant(), ready = true, geminiConfigured = gemini.Configured }));
// Separate dependency probe; the ordinary /health endpoint remains a process-liveness check.
app.MapGet("/health/backend", async (IHttpClientFactory factory, CancellationToken ct) =>
{
    try
    {
        using var response = await factory.CreateClient("CareerApi").GetAsync("health", ct);
        if (response.IsSuccessStatusCode)
        {
            using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Object &&
                root.TryGetProperty("app", out var identity) && identity.ValueKind == System.Text.Json.JsonValueKind.String &&
                identity.GetString() == "JobMatch.CSharp.Api" &&
                root.TryGetProperty("ready", out var ready) && ready.ValueKind == System.Text.Json.JsonValueKind.True)
                return Results.Json(new { ready = true });
        }
    }
    catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { }
    return Results.Json(new { ready = false }, statusCode: 503);
});
app.MapControllers();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
if (args.Contains("--check-gemini"))
{
    using var scope = app.Services.CreateScope();
    try
    {
        var service = scope.ServiceProvider.GetRequiredService<GeminiService>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var reply = await service.Reply([new JobMatchAI.Web.Models.ChatTurn("user", "Reply with one short greeting for a connection test.")], timeout.Token);
        Console.WriteLine("Gemini VERIFIED: a valid text reply was received.");
    }
    catch (ChatException e) { Console.WriteLine("Gemini check: " + e.Code + ". " + e.Message); Environment.ExitCode = 1; }
    return;
}
using (var migrationScope=app.Services.CreateScope())
    await migrationScope.ServiceProvider.GetRequiredService<PrivateResumeStore>().MigrateLegacy();
app.Run();
public sealed class WebAssemblyMarker
{
}
