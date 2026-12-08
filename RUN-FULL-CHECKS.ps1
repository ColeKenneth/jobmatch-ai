$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$logDir = Join-Path $env:USERPROFILE ('JobMatchAI-TestLogs-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $logDir | Out-Null
$env:Database__Provider = 'Sqlite'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:JobMatch__AutoDemo = 'false'
$env:JobMatch__Azure = 'false'
Remove-Item Env:ConnectionStrings__DefaultConnection,Env:Database__InitializeDedicatedPostgres -ErrorAction SilentlyContinue
function Run-Check($name, [string[]]$arguments) {
    Write-Host "`n=== $name ==="
    & dotnet @arguments 2>&1 | Tee-Object -FilePath (Join-Path $logDir "$name.txt")
    if ($LASTEXITCODE -ne 0) { throw "$name failed. Logs: $logDir" }
}
Run-Check 'restore' @('restore','JobMatchAI.API.slnx')
Run-Check 'build' @('build','JobMatchAI.API.slnx','-c','Release','--no-restore')
Run-Check 'backend-tests' @('test','JobMatchAI.Tests/JobMatchAI.Tests.csproj','-c','Release','--no-build','--logger','trx','--results-directory',$logDir)
Run-Check 'workflow-tests' @('run','--project','JobMatchAI.Workflow.Tests/JobMatchAI.Workflow.Tests.csproj','-c','Release','--no-build')
Run-Check 'web-tests' @('run','--project','JobMatchAI.Web.Tests/JobMatchAI.Web.Tests.csproj','-c','Release','--no-build')
Write-Host "ALL LOCAL CHECK COMMANDS PASSED. Logs: $logDir" -ForegroundColor Green
