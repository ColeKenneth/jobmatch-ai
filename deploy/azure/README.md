# Azure integration candidate (not a release)

Use the existing team subscription. The Compose example is for a Linux VM, not App Service. It binds API and web to loopback behind Caddy; VM and DNS may cost money.

PostgreSQL support is experimental and requires an empty dedicated database with explicit initialization approval. Never use an existing production database with this candidate. Existing EF migration history is preserved but is not updated for the new model. Do not run `dotnet ef database update` against it. A reviewed migration and backup/restore test are required.

Run `bash deploy/local/test-all.sh` first. Review all failing tests. Configure `.env` privately from `.env.example`; use PostgreSql and an empty integration database. Set INITIALIZE_DEDICATED_POSTGRES=true only after verifying the target. Run `bash deploy/azure/start.sh` only on an approved VM and `bash deploy/azure/check.sh` after startup. Configure stable secret settings and backup both PostgreSQL and private data/encryption keys. No demo or local account records should be uploaded.

The trained ranking model is absent and /api/Resume is intentionally unavailable in this candidate. No Azure deployment or PostgreSQL runtime test was performed.
