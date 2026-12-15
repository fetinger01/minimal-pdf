<#
.SYNOPSIS
    Builds the test harness against the app's source and runs its scenarios.

.DESCRIPTION
    The harness opens the real Minimal PDF window many times, sends it keys and wheel turns, moves
    the pointer and reads the screen, so leave the PC alone while it runs: about three minutes for
    all of them. It writes its test PDFs to tests\harness\pdfs and its report to
    tests\harness\report.txt; Git ignores both.

.PARAMETER Scenarios
    Comma-separated names, or all. The names are in the Scenarios table of Harness.cs:
    basic, fit, zoom, anchor, keys, hud, errors, rapid, close, big, mixed, long, memory, tops,
    screen, mem2, edge, limit, scan, stripes, guide.

.PARAMETER AppDir
    The folder holding ViewerWindow.cs. Default: the repository root.

.PARAMETER At
    Where the windows open, as left,top in WPF units of the primary display. Default: 30,10. Give a
    point on a second display to test there; left of a primary display the numbers are negative.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tests\harness\run.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tests\harness\run.ps1 -Scenarios screen,zoom
#>
[CmdletBinding()]
param(
    [string[]] $Scenarios = @('all'),
    [string] $AppDir,
    [ValidatePattern('^-?\d+(\.\d+)?,-?\d+(\.\d+)?$')]
    [string] $At
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$here = $PSScriptRoot
if (-not $AppDir) { $AppDir = Split-Path -Parent (Split-Path -Parent $here) }
$AppDir = (Resolve-Path -LiteralPath $AppDir).Path

# The first dotnet with a .NET 10 SDK or later; the same search as Resolve-Dotnet in scripts\build.ps1.
$candidates = @()
$onPath = Get-Command 'dotnet' -ErrorAction SilentlyContinue
if ($onPath) { $candidates += $onPath.Source }
if ($env:DOTNET_ROOT) { $candidates += (Join-Path $env:DOTNET_ROOT 'dotnet.exe') }
if ($env:LOCALAPPDATA) { $candidates += (Join-Path (Join-Path (Join-Path $env:LOCALAPPDATA 'Microsoft') 'dotnet') 'dotnet.exe') }
$dotnet = $null
foreach ($candidate in $candidates) {
    if (-not (Test-Path -LiteralPath $candidate)) { continue }
    $folder = Split-Path -Parent $candidate
    if ((Test-Path -LiteralPath (Join-Path $folder 'shared')) -and -not (Test-Path -LiteralPath (Join-Path $folder 'sdk'))) { continue }
    $version = @(& $candidate --version)
    if ($LASTEXITCODE -eq 0 -and $version.Count -gt 0 -and "$($version[0])" -match '^(\d+)\.' -and [int] $Matches[1] -ge 10) { $dotnet = $candidate; break }
}
if (-not $dotnet) { throw 'The .NET 10 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/10.0' }

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
& $dotnet build (Join-Path $here 'Harness.csproj') --configuration Release --verbosity quiet --nologo "-p:AppDir=$AppDir"
if ($LASTEXITCODE -ne 0) { throw 'The harness did not build.' }

$exe = Join-Path $here 'bin\Release\net10.0-windows10.0.19041.0\MinimalPdfHarness.exe'
$pdfs = Join-Path $here 'pdfs'
$report = Join-Path $here 'report.txt'
if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report -Force }
& $exe gen $pdfs
# One argument, comma-separated, whether the names came as 'a,b' or as the list a,b.
$names = (($Scenarios -join ',') -split '[,\s]+' | Where-Object { $_ }) -join ','
if ($At) { $env:HARNESS_AT = $At }
& $exe run $pdfs $report $names
$code = $LASTEXITCODE
if (-not (Test-Path -LiteralPath $report)) { throw "The harness did not start (exit code $code). It needs the .NET Desktop Runtime 10 where Windows looks for it, in Program Files." }
Write-Host ''
Write-Host "Report: $report"
# The harness process can end with a fault in the display driver while it shuts down, after the
# report is complete, so the result is read from the report and not from the exit code.
$summary = Select-String -LiteralPath $report -Pattern '^== (\d+) passed, (\d+) failed' | Select-Object -Last 1
if (-not $summary) { throw "The harness did not finish (exit code $code)." }
if ([int] $summary.Matches[0].Groups[2].Value -gt 0) { exit 1 }
if ([int] $summary.Matches[0].Groups[1].Value -eq 0) { throw "No check ran. Is '$names' a scenario name? They are listed in the Scenarios table of Harness.cs." }
