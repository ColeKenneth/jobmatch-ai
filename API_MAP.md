# C# architecture and endpoint map

The browser uses ASP.NET Core MVC (`JobMatchAI.Web`) on loopback port 5080.
Its `CareerApi` service calls the bundled C# API on loopback port 5280 using a
JWT held in an encrypted/signed, HttpOnly authentication cookie. The browser
never uses a localStorage JWT or receives the Gemini API key.

The API is based on `ColeKenneth/jobmatch-ai`, `feature/ai`, commit
`7cdf849b787cf5b2333be3397c39b79d8533ccd2`, with local package changes:
SQLite startup, local staff provisioning, resource ownership, live-account token
validation, employer verification/publication controls, recruitment, inbox,
audit events and alumni resume support. Cole's original checkout is untouched.
This ZIP has not been pushed to GitHub.

| Operation | API route |
| --- | --- |
| Register / login | POST `api/Auth/register`, POST `api/Auth/login` |
| Current account | GET / PUT `api/Users/me` |
| Public approved vacancies | GET `api/JobPostings/active`, GET `api/JobPostings/{id}` |
| Skills | GET `api/Skills` |
| Student profile | GET `api/Students/user/{userId}`, POST/PUT `api/Students` / `{id}` |
| Student resume text | POST `api/Students/{id}/upload-resume` |
| Student skills / certifications | GET/POST respective `api/StudentSkills/student/{id}` and `api/Certifications/student/{id}` |
| Alumni profile | GET `api/Alumni/user/{userId}`, POST/PUT `api/Alumni` / `{id}` |
| Alumni resume | GET / multipart POST `api/workflow/alumni/resume` |
| Employer profile | GET `api/Employers/user/{userId}`, POST/PUT `api/Employers` / `{id}` |
| Employer vacancies | GET `api/JobPostings/employer/{id}`, POST `api/JobPostings`, PATCH close/reopen |
| Candidate application | POST `api/workflow/applications/{jobId}` |
| Role-scoped applications | GET `api/workflow/applications` |
| Status + transactional inbox event | POST `api/workflow/applications/{id}/status` |
| Conversations / messages | GET `api/workflow/inbox`, GET/POST `api/workflow/inbox/{id}` |
| Selected AI-context handoff | POST `api/workflow/support` |
| Support resolution | POST `api/workflow/inbox/{id}/resolve` |
| Staff counts / audit / review records | GET `api/workflow/staff` |
| Employer verification | POST `api/workflow/staff/employers/{id}/verify` |
| Vacancy approval | POST `api/workflow/staff/jobs/{id}/approve` |
| Admin user directory | GET `api/Users` |
| Admin active access | POST `api/workflow/staff/users/{id}/state` |
| Student placement records | GET `api/Placements/student/{id}` |
| Saved match records | GET `api/MatchResults/student/{id}` |
| Gemini | Server-side `generateContent` request from the MVC app |

Every modifying MVC request requires an antiforgery token. API writes require
validated bearer identity, role and resource ownership. Public registration
cannot request staff roles. Token validation checks the database's current
active status and role. Role changes/deactivation invalidate stale API access;
the frontend also validates its account session with the API.

SQLite is the runtime data store for this separate package. Accounts, approvals,
applications, conversation messages, selected resume text and audit events
persist in `Data/jobmatch.db`. Application creation and its counter are saved in
one transaction; hiring-status changes and their inbox messages are committed
together. Duplicate applications have a database unique constraint. Concurrent
status updates use an EF concurrency token. Hired student applications create
or update the corresponding placement record.

The optional imported ML/Presidio pipeline source remains available for future
integration, but model-evaluation and AI resume-extraction routes are disabled
with a clear 503 setup response. The normal student/alumni document parser and
Gemini chat do not depend on a trained ML model. No automatic account migration,
PostgreSQL schema upgrade, public hosting or email delivery is performed.

## Second-review corrections · 20 November 2026

Private skills/certification/history/recommendation routes no longer permit
anonymous access. Owner/authorized-role checks still apply after sign-in.
Public job-skill reads follow vacancy approval/verification rules. Candidate
recommendation-detail reads correctly allow the candidate while denying
unrelated candidates. Profile/vacancy edits and moderation resets share a
transaction, so an edited record cannot retain stale publication approval.

Application deadlines are enforced as UTC instants. The employer's date input
is normalized to the end of the selected Philippine day. Alumni graduation
calendar validation also uses the Philippine date. Support resolution uses a
concurrency token; stale record writes return an actionable conflict response.
The frontend rejects incomplete account-verification responses and preserves
application drafts when the API refuses a save.
