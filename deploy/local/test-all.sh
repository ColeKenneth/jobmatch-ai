#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
# Run only in a separate terminal with no production credentials loaded.
unset Database__Provider Database__InitializeDedicatedPostgres ConnectionStrings__DefaultConnection JobMatch__Azure JobMatch__AutoDemo
export Database__Provider=Sqlite
export ASPNETCORE_ENVIRONMENT=Development
dotnet build JobMatchAI.API.slnx -c Release
dotnet test JobMatchAI.Tests/JobMatchAI.Tests.csproj -c Release --no-build
dotnet run --project JobMatchAI.Workflow.Tests/JobMatchAI.Workflow.Tests.csproj -c Release --no-build
dotnet run --project JobMatchAI.Web.Tests/JobMatchAI.Web.Tests.csproj -c Release --no-build
