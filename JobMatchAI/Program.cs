using JobMatchAI.Application.Authentication.Interfaces;
using JobMatchAI.Application.Authentication.Services;
using JobMatchAI.Application.Services.Implementations;
using JobMatchAI.Application.Services.Interfaces;
using JobMatchAI.Infrastructure.Data;
using JobMatchAI.Middleware;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using System.Text;
using Microsoft.AspNetCore.RateLimiting;
using JobMatchAI.Infrastructure.AI.Services;
using ManagedCode.Presidio.Analyzer;
using ManagedCode.Presidio.Anonymizer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.ML;
using Microsoft.SemanticKernel;

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);
var azure = builder.Configuration["JobMatch:Azure"] == "true";
if (azure) {
    if (builder.Configuration["JobMatch:AutoDemo"] == "true" || args.Any(a => a is "--add-sample-data" or "--remove-sample-data" or "--ensure-defense-samples" or "--import-four-demo-vacancies")) throw new InvalidOperationException("Demo operations are disabled on Azure.");
    builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 32L * 1024 * 1024);
}
// Reuse the existing launcher-managed Gemini credentials without writing them into source.
if (string.IsNullOrWhiteSpace(builder.Configuration["AI:ApiKey"]))
{
    var webGemini = new ConfigurationBuilder().AddUserSecrets("jobmatch-csharp-frontend-v2").AddEnvironmentVariables().Build();
    var key = webGemini["Gemini:ApiKey"];
    var model = webGemini["Gemini:Model"];
    if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(model))
    {
        builder.Configuration["AI:ApiKey"] = key;
        builder.Configuration["AI:ModelId"] = model;
    }
}

var dataDirectory = Path.GetFullPath(builder.Configuration["Data:Directory"] ?? Path.Combine(builder.Environment.ContentRootPath, "../Data"));
Directory.CreateDirectory(dataDirectory);
if (string.IsNullOrWhiteSpace(builder.Configuration["Jwt:Key"]))
{
    var keyFile = Path.Combine(dataDirectory, "signing.key");
    if (!File.Exists(keyFile))
    {
        using var keyStream = new FileStream(keyFile, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(keyStream);
        writer.Write(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64)));
        writer.Flush();
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
    builder.Configuration["Jwt:Key"] = File.ReadAllText(keyFile);
}
if (System.Text.Encoding.UTF8.GetByteCount(builder.Configuration["Jwt:Key"]!) < 32) throw new InvalidOperationException("JWT key must contain at least 32 bytes.");

var provider = builder.Configuration["Database:Provider"] ?? "Sqlite";
var postgres = provider.Equals("PostgreSql", StringComparison.OrdinalIgnoreCase);
if (!postgres && !provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Unsupported Database:Provider.");
var pgConnection = builder.Configuration.GetConnectionString("DefaultConnection");
if (postgres && string.IsNullOrWhiteSpace(pgConnection))
    throw new InvalidOperationException("PostgreSQL requires ConnectionStrings__DefaultConnection.");
builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (postgres) options.UseNpgsql(pgConnection!);
    else options.UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(dataDirectory, "jobmatch.db"), ForeignKeys = true }.ToString());
});

builder.Services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
builder.Services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();
builder.Services.AddSingleton<MLContext>(sp => new MLContext(seed: 42));
builder.Services.AddSingleton<Kernel>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var kernelBuilder = Kernel.CreateBuilder();

    kernelBuilder.AddGoogleAIGeminiChatCompletion(
        modelId: config["AI:ModelId"] ?? "gemini-1.5-flash",
        apiKey: config["AI:ApiKey"]!
    );

    return kernelBuilder.Build();
});

builder.Services.AddSingleton<ICandidateRankingService>(provider =>
    new CandidateRankingService(Path.Combine(AppContext.BaseDirectory, "MLModels", "candidateRankingModel.zip")));

builder.Services.AddSingleton<AnalyzerEngine>();
builder.Services.AddSingleton<AnonymizerEngine>();
builder.Services.AddSingleton<IAnonymizationService, AnonymizationService>();

builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton<JobMatchAI.Security.IRegistrationMail, JobMatchAI.Security.RegistrationMail>();
builder.Services.AddSingleton<JobMatchAI.Security.RegistrationVerification>();
builder.Services.AddScoped<ISkillNormalizationService, SkillNormalizationService>();

// Add services to the container.
builder.Services.AddScoped<JobMatchAI.Middleware.OwnershipFilter>();
builder.Services.AddControllers(o => o.Filters.AddService<JobMatchAI.Middleware.OwnershipFilter>());
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("workflow", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 90, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("authentication", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.Services.AddScoped<ISkillService, SkillService>();
builder.Services.AddScoped<IEmployerService, EmployerService>();
builder.Services.AddScoped<IJobPostingService, JobPostingService>();
builder.Services.AddScoped<IJobSkillService, JobSkillService>();
builder.Services.AddScoped<AcademicRecordService>();
builder.Services.AddScoped<JobMatchAI.Middleware.SampleData>();
builder.Services.AddScoped<IStudentService, StudentService>();
builder.Services.AddScoped<IStudentSkillService, StudentSkillService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IAlumniService, AlumniService>();
builder.Services.AddScoped<ICertificationService, CertificationService>();
builder.Services.AddScoped<IInternshipService, InternshipService>();
builder.Services.AddScoped<IEmploymentHistoryService, EmploymentHistoryService>();
builder.Services.AddScoped<IMatchResultService, MatchResultService>();
builder.Services.AddScoped<IPlacementService, PlacementService>();
builder.Services.AddScoped<IResumeParserService, ResumeParserService>();
builder.Services.AddScoped<ISkillExtractorService, SkillExtractorService>();
builder.Services.AddScoped<IResumeService, ResumeService>();
builder.Services.AddScoped<IMatchingEngineService, MatchingEngineService>();
builder.Services.AddScoped<ICandidateScoringService, CandidateScoringService>();


builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var userId = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                if (!Guid.TryParse(userId, out var id))
                {
                    context.Fail("Invalid identity");
                    return;
                }
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (user == null || !user.IsActive || !context.Principal!.IsInRole(user.Role.ToString()))
                    context.Fail("Account is inactive or its role has changed. Sign in again.");
                // A password change or reset makes older tokens invalid.
                else if (context.Principal.FindFirst(JobMatchAI.Application.Authentication.Services.JwtTokenGenerator.CredentialStampClaim)?.Value is { } stamp
                    && stamp != JobMatchAI.Application.Authentication.Services.JwtTokenGenerator.CredentialStamp(user.PasswordHash))
                    context.Fail("Your password was changed. Sign in again.");
            }
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!))
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste your JWT token below."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 31 * 1024 * 1024;
});

var app = builder.Build();
// The website calls this API from the same machine and sends each visitor's address in X-Forwarded-For.
// Only loopback callers are trusted (the framework default), so rate limits apply per visitor, not to
// every visitor at once, and a remote caller cannot choose its own address.
app.UseForwardedHeaders(new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor,
    ForwardLimit = 1
});
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (postgres)
    {
        // Never run the legacy migration history against an existing teammate database.
        // Explicit opt-in is required for an empty, dedicated integration database.
        if (builder.Configuration["Database:InitializeDedicatedPostgres"] != "true")
            throw new InvalidOperationException("PostgreSQL candidate requires a dedicated database and explicit initialization approval; do not point at an existing production database.");
        if (args.Contains("--backup"))
            throw new InvalidOperationException("Use pg_dump plus a private data-directory backup for PostgreSQL.");
        // Refuse databases created by another app or an older schema. This marker is only
        // written after EF creates a completely new, dedicated candidate database.
        await using var connection = new Npgsql.NpgsqlConnection(pgConnection!);
        await connection.OpenAsync();
        await using var marker = new Npgsql.NpgsqlCommand("SELECT to_regclass('public.jobmatch_candidate_schema_v1') IS NOT NULL", connection);
        if (!(bool)(await marker.ExecuteScalarAsync())!)
        {
            await using var existing = new Npgsql.NpgsqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public'", connection);
            if (Convert.ToInt64(await existing.ExecuteScalarAsync()) != 0)
                throw new InvalidOperationException("Existing PostgreSQL schema detected. An explicit reviewed migration is required; no changes were made.");
            if (!await db.Database.EnsureCreatedAsync())
                throw new InvalidOperationException("PostgreSQL initialization did not create a fresh schema.");
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE public.jobmatch_candidate_schema_v1 (version integer PRIMARY KEY); INSERT INTO public.jobmatch_candidate_schema_v1 VALUES (1)");
        }
        await db.Users.AsNoTracking().Select(x => x.Id).Take(1).ToListAsync();
    }
    else await db.Database.EnsureCreatedAsync();
    await VacancyDetailsSchema.EnsureColumnsAsync(db);
    await FeedSchema.EnsureTablesAsync(db);
    if (args.Contains("--create-staff"))
    {
        await JobMatchAI.Middleware.StaffBootstrap.Run(db, scope.ServiceProvider.GetRequiredService<IPasswordHasher>());
        return;
    }
    // Local maintenance: a consistent backup while the app keeps running (SQLite online backup API).
    if (args.Contains("--backup"))
    {
        var index = Array.IndexOf(args, "--backup");
        var target = Path.GetFullPath(index + 1 < args.Length ? args[index + 1] : Path.Combine(dataDirectory, "..", "Backups", "manual-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
        Directory.CreateDirectory(target);
        foreach (var name in new[] { "jobmatch.db", "registration.db" })
        {
            var source = Path.Combine(dataDirectory, name);
            if (!File.Exists(source)) continue;
            using var from = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = source, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly }.ToString());
            using var to = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(target, name) }.ToString());
            from.Open();
            to.Open();
            from.BackupDatabase(to);
        }
        foreach (var name in new[] { "signing.key", "SAMPLE-ACCOUNTS.txt" })
            if (File.Exists(Path.Combine(dataDirectory, name)))
                File.Copy(Path.Combine(dataDirectory, name), Path.Combine(target, name), true);
        static void CopyFolder(string from, string to)
        {
            if (!Directory.Exists(from)) return;
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, true);
            }
        }
        CopyFolder(Path.Combine(dataDirectory, "private-resumes"), Path.Combine(target, "private-resumes"));
        CopyFolder(Path.Combine(dataDirectory, "application-plans"), Path.Combine(target, "application-plans"));
        // The website's encryption keys live in this Windows user's profile; they can only be used by the same account.
        CopyFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ASP.NET", "DataProtection-Keys"), Path.Combine(target, "DataProtection-Keys"));
        Console.WriteLine("Backup saved: " + target);
        return;
    }
    // Local maintenance: add or remove the marked sample data from the server's own console (launcher options).
    if (args.Contains("--add-sample-data") || args.Contains("--remove-sample-data") || args.Contains("--ensure-defense-samples"))
    {
        var sample = ActivatorUtilities.CreateInstance<JobMatchAI.Middleware.SampleData>(scope.ServiceProvider);
        var actor = await db.Users.Where(u => u.Role == JobMatchAI.Domain.Enums.UserRole.Admin || u.Role == JobMatchAI.Domain.Enums.UserRole.PlacementOfficer)
            .OrderBy(u => u.CreatedAt).Select(u => u.Id).FirstOrDefaultAsync();
        if (args.Contains("--ensure-defense-samples"))
        {
            if (builder.Configuration["JobMatch:AutoDemo"] != "true" ||
                !string.Equals(Path.GetFileName(dataDirectory), "DefenseDemo", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(Path.GetDirectoryName(dataDirectory)), "Data", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Automatic samples require the isolated Data/DefenseDemo directory.");
            var status = await sample.StatusAsync();
            if (!status.Present) status = await sample.AddAsync(actor);
            if (status.Vacancies == 0 || status.Companies == 0 || !await db.Skills.AnyAsync() || status.Posts == 0)
                throw new InvalidOperationException("Demo records are incomplete. Preserve the database and inspect the initialization log.");
            Console.WriteLine($"DEMO READY: {status.Companies} companies, {status.Vacancies} vacancies, {status.Posts} feed posts, {await db.Skills.CountAsync()} skills.");
        }
        else if (args.Contains("--add-sample-data"))
        {
            var status = await sample.AddAsync(actor);
            Console.WriteLine($"Sample data added: {status.Companies} companies, {status.Vacancies} vacancies, {status.Accounts} accounts, {status.Posts} feed posts. Sign-in details: Data/SAMPLE-ACCOUNTS.txt");
        }
        else
            Console.WriteLine($"Sample data removed: {await sample.RemoveAsync(actor)} sample accounts. Real accounts were not changed.");
        return;
    }
    if (args.Contains("--import-four-demo-vacancies"))
    {
        await JobMatchAI.Middleware.FourDemoVacancies.RunAsync(db, builder.Configuration, dataDirectory);
        return;
    }
    if (args.Contains("--reset-staff-password"))
    {
        await JobMatchAI.Middleware.StaffBootstrap.ResetPassword(db, scope.ServiceProvider.GetRequiredService<IPasswordHasher>());
        return;
    }
}

app.UseMiddleware<ExceptionHandlingMiddleware>();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}


if (!app.Environment.IsDevelopment() && !azure) app.UseHttpsRedirection();
if (azure) app.Use(async (context, next) => { if (context.Request.Path.StartsWithSegments("/api/sample-data")) { context.Response.StatusCode = 404; return; } await next(); });
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/Resume"))
    {
        context.Response.StatusCode = 503;
        await context.Response.WriteAsJsonAsync(new
        {
            message = "Trained ML model and evaluated ranking pipeline are not installed. Saved match records remain available."
        });
        return;
    }
    await next();
});

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();
app.MapGet("/health", async (AppDbContext db) => await db.Database.CanConnectAsync()
    ? Results.Ok(new
    {
        app = "JobMatch.CSharp.Api",
        version = "2026.11.roles2",
        instance = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(app.Environment.ContentRootPath).ToUpperInvariant()))).ToLowerInvariant(),
        ready = true,
        database = postgres ? "PostgreSql" : "Sqlite",
        registrationEmailConfigured = JobMatchAI.Security.RegistrationMail.IsConfigured(app.Configuration)
    })
    : Results.StatusCode(503));
app.MapControllers();

app.Run();

public partial class ApiAssemblyMarker
{
}
