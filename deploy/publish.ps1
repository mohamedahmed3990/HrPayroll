<#
.SYNOPSIS
  Builds the release package of the HR payroll web application, ready to copy to the server.

.DESCRIPTION
  Produces a folder with everything the site needs (compiled views, Arabic/English resources, CSS and scripts).
  Without -SelfContained the server needs the .NET 8 runtime ("ASP.NET Core Hosting Bundle" for IIS).
  With -SelfContained the runtime is included, so the folder runs on a server that has no .NET installed (larger package).

  The package contains no passwords and no connection string for production: those are supplied on the server
  (see docs/DEPLOYMENT.md). appsettings.Development.json is left out on purpose.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File deploy\publish.ps1 -Output C:\Deploy\HrPayroll
#>
param(
    [string]$Output = (Join-Path (Split-Path $PSScriptRoot -Parent) "publish"),
    [switch]$SelfContained,
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root "src\HrPayroll.Web\HrPayroll.Web.csproj"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "The .NET SDK was not found." }
if (Test-Path $Output) {
    Write-Host "Cleaning $Output ..."
    Remove-Item -Path (Join-Path $Output "*") -Recurse -Force
}

$args = @("publish", $project, "-c", "Release", "-o", $Output, "--nologo")
if ($SelfContained) { $args += @("--self-contained", "true", "-r", $Runtime) } else { $args += @("--self-contained", "false") }
Write-Host "dotnet $($args -join ' ')"
& dotnet @args
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

# The development settings (a known admin password!) must never ship.
$dev = Join-Path $Output "appsettings.Development.json"
if (Test-Path $dev) { Remove-Item $dev -Force; Write-Host "Removed appsettings.Development.json from the package." }

$dll = Join-Path $Output "HrPayroll.Web.dll"
if (-not (Test-Path $dll)) { throw "The package is incomplete: HrPayroll.Web.dll is missing." }
$size = (Get-ChildItem $Output -Recurse | Measure-Object Length -Sum).Sum
Write-Host ("Done. {0:N1} MB in {1}" -f ($size / 1MB), $Output)
Write-Host "Next: docs\DEPLOYMENT.md (IIS or Windows service) and deploy\sql\HrPayroll-schema.sql for the database."
