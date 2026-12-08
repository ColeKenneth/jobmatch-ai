# WCC JobMatch AI

AI-assisted career and employment platform for the World Citi Colleges – Quezon City community.

**Your Skills. Your Future. Your Next Chapter.**

## Overview

JobMatch AI is a capstone project designed to connect students and alumni with relevant career opportunities, support employers in publishing vacancies, and help placement personnel manage career services. The application combines a C# web interface, a REST API, academic and employment records, and AI-assisted career guidance through Jay-Jay.

## Features

- Role-based interfaces for students, alumni, employers, administrators and placement officers.
- Account registration, authentication and profile management.
- Job discovery, skills-based recommendations and resume review interfaces.
- Jay-Jay AI career assistant using Google Gemini.
- Vacancy management, placement monitoring and reporting interfaces.
- Responsive WCC-branded web interface.

The student-facing profile is intended to exclude GWA, Year Level and Student ID following the adviser’s requested changes. Backend validation and registrar workflows must be checked separately before production release.

## Technology stack

| Layer | Technology |
| --- | --- |
| Frontend | ASP.NET Core MVC, Razor, HTML, CSS, JavaScript |
| Backend | ASP.NET Core Web API, C#, .NET 10 |
| Persistence | PostgreSQL, Entity Framework Core, Npgsql |
| Authentication | JWT bearer authentication, Argon2 password hashing, MVC cookies |
| AI | Google Gemini (web assistant); ML.NET and Semantic Kernel dependencies in the backend |
| Testing | xUnit backend tests; executable frontend check suite |
| Deployment target | Microsoft Azure |

## Repository structure

```text
jobmatch-ai/
├── JobMatchAI/                     # REST API startup project
├── JobMatchAI.Application/         # Application services and DTOs
├── JobMatchAI.Domain/              # Domain entities and enums
├── JobMatchAI.Infrastructure.AI/    # AI infrastructure
├── JobMatchAI.Infrastructure.Data/  # EF Core persistence and migrations
├── JobMatchAI.Tests/               # Backend tests
├── JobMatchAI.Web/                 # MVC frontend and static assets
├── JobMatchAI.Web.Tests/           # Frontend automated checks
├── JobMatchAI.API.slnx             # Integrated solution
└── README.md
```

Architecture: Browser → MVC frontend → REST API → PostgreSQL. The frontend also communicates with Gemini through server-side services. The original backend is the authoritative implementation; verify API contracts before enabling all frontend workflows.

## Local development

Prerequisites: .NET 10 SDK, PostgreSQL, Git, and an EF Core CLI version compatible with the repository's EF Core packages. Use a dedicated development database, never the live database.

```powershell
git clone https://github.com/ColeKenneth/jobmatch-ai.git
cd jobmatch-ai
dotnet restore JobMatchAI.API.slnx
dotnet build JobMatchAI.API.slnx -c Release
```

Existing contributors should pull the latest approved changes rather than create another repository.

### Configuration

Set the following configuration values securely for the appropriate process, using local user secrets or environment variables. Do not commit actual credentials.

| Application | Environment variable | Purpose |
| --- | --- | --- |
| API | `ConnectionStrings__DefaultConnection` | PostgreSQL connection string |
| API | `Jwt__Key` | Strong secret signing key |
| API | `Jwt__Issuer` | Token issuer |
| API | `Jwt__Audience` | Token audience |
| Web | `Backend__BaseUrl` | Actual backend API base URL |
| Web | `Gemini__ApiKey` | Gemini API secret |
| Web | `Gemini__Model` | Supported Gemini model |
| Web | `AllowedHosts` | Approved public hostnames |
| Web | `JobMatch__AutoDemo` | Set to `false` for non-demo operation |
| Web | `JobMatch__Azure` | Azure-specific behavior; review storage and proxy settings before enabling |
| Web | `Data__Directory` | Persistent private data directory, required for Azure-specific key persistence |

Review the current backend for any additional authentication, email delivery or AI settings required by its implementation.

### Database setup

Create an empty development PostgreSQL database and configure the API connection string to point to it. Review migration history and confirm the target before applying migrations:

```powershell
dotnet ef migrations list --project JobMatchAI.Infrastructure.Data --startup-project JobMatchAI
dotnet ef database update --project JobMatchAI.Infrastructure.Data --startup-project JobMatchAI
```

Never run these commands against production without an approved migration and backup plan.

### Run locally

Start the API in one terminal (with API configuration already supplied):

```powershell
dotnet dev-certs https --trust
dotnet run --project JobMatchAI/JobMatchAI.csproj --launch-profile https
```

Start the web application in a second terminal (with web configuration already supplied):

```powershell
$env:Backend__BaseUrl = 'https://localhost:7234/'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:JobMatch__AutoDemo = 'false'
dotnet run --project JobMatchAI.Web/JobMatchAI.Web.csproj --no-launch-profile --urls http://localhost:5081
```

Open `http://localhost:5081`. The API's development Swagger UI is available at `https://localhost:7234/swagger` when the API starts successfully. Adjust ports if necessary. These commands describe local development, not a production deployment.

## Automated testing

```powershell
dotnet build JobMatchAI.API.slnx -c Release
dotnet test JobMatchAI.Tests/JobMatchAI.Tests.csproj -c Release --no-build
dotnet run --project JobMatchAI.Web.Tests/JobMatchAI.Web.Tests.csproj -c Release --no-build
```

Recorded results from the pre-merge integration workspace: eight projects compiled, 403 backend tests passed and 227 frontend checks passed (630 total). The frontend checks did not perform live API or Gemini calls. Re-run all tests on the merged main branch; these historical results are not evidence of successful production deployment or participant UAT.

## Azure deployment handoff

Microsoft Azure is the intended production platform. Deploy from the approved main branch of this repository. A proposed configuration is separate ASP.NET Core web and API services with a persistent PostgreSQL database (for example, Azure App Service and Azure Database for PostgreSQL), subject to runtime support, budget and team approval.

1. Publish the API and MVC projects separately in Release configuration; select a compatible .NET 10 runtime or approved container deployment.
2. Configure PostgreSQL networking, TLS, least-privilege database access, backups and approved migrations.
3. Set the application configuration and secrets in Azure, preferably using protected application settings or Key Vault. Set `Backend__BaseUrl` to the deployed API URL; configure allowed hosts, HTTPS and trusted proxy handling.
4. Configure persistent private storage and Data Protection keys; validate session behavior before scaling out. Keep demo mode disabled.
5. Review frontend API routes and DTO compatibility with the merged backend, including account verification, password recovery, resume uploads and AI matching. Configure email and AI services as applicable.
6. Securely migrate or provision authorized administrator and placement officer accounts. Preserve existing records and password hashes only when compatible; verify recovery and restart persistence. Never publish production account credentials or database backups in GitHub.
7. Verify login, role authorization, email delivery, resume privacy, upload limits, AI responses, database persistence, monitoring, backup recovery and external HTTPS access. Complete UAT before admitting real student records.

Azure student credits are finite; review service pricing and monitor usage. A production URL will be added after deployment and verification. Temporary tunnels are not the production hosting architecture.

## Security and privacy

- Keep secrets, private resumes, student records, backups and local databases out of Git.
- Review existing public commit history for accidentally exposed credentials; rotate any exposed secrets.
- Use synthetic records for testing until production privacy and security checks are complete.
- Enforce authorization on the API as well as the UI; restrict administrative functions and private files.
- Use HTTPS and persistent protected keys; test authentication and recovery after restart.

## Contribution workflow

This repository is the shared main codebase. Use feature branches and pull requests for changes, review with the team, and run tests before merging into `main`. Do not overwrite the main branch or introduce a parallel authoritative repository.

## Project status

Capstone project — frontend integration submitted and reported merged by the team. Live API compatibility, permanent account migration, production security review, Azure deployment and final UAT remain release verification tasks.

Developed for World Citi Colleges – Quezon City as an academic capstone project.


## FINAL v1.1 integration candidate

This update ports the locally tested standalone source into the existing repository layout. It retains the original test project, HTTPS launch profiles and original PostgreSQL migration files. Run `bash deploy/local/test-all.sh`, `bash deploy/local/start.sh`, then `bash deploy/local/check.sh` in a second terminal. These scripts default to local SQLite. For dedicated PostgreSQL testing, see `deploy/azure/README.md`. Existing production databases must not be used before migration review. Local account recovery was a data operation, not a source-code fix; provision authorized staff securely on the target. The trained ranking model is missing and the legacy Resume API returns 503 intentionally. The integrated build, PostgreSQL, real email, and Azure remain unverified.
