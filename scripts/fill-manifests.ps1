<#
.SYNOPSIS
    Fills the winget, Scoop and Chocolatey templates from a published GitHub Release.

.DESCRIPTION
    Reads the release tagged v<Version> from the GitHub REST API. For each of the four release
    files it takes the SHA-256 from the "digest" field that GitHub computes for release assets,
    for example "sha256:4e1f...", and falls back to downloading and hashing the file when a digest
    is missing. It then cross-checks every hash against the release's SHA256SUMS.txt.

    The templates in packaging/ are never modified. Filled copies go to dist/packaging/<version>/:
      winget/manifests/m/MinimalSoftware/MinimalPDF/<version>/   the three winget manifests, ready for a PR
      scoop/minimal-pdf.json                                     the Scoop manifest
      chocolatey/minimal-pdf/                                    minimal-pdf.nuspec and tools/, ready for choco pack

    Tokens it fills: __VERSION__, __RELEASE_DATE__, __RELEASE_URL__, __URL_SETUP_X64__,
    __URL_SETUP_ARM64__, __URL_PORTABLE_X64__, __URL_PORTABLE_ARM64__ and the matching
    __SHA256_*__ values. Drafts are invisible to this API, so publish the release first.

.PARAMETER Version
    The release version, for example 1.0.0. A leading v is accepted.

.PARAMETER Repository
    The GitHub repository as owner/name. Default: fetinger01/minimal-pdf.

.PARAMETER Token
    Optional GitHub token, for a higher API rate limit. Default: GH_TOKEN or GITHUB_TOKEN.

.PARAMETER VerifyDownloads
    Also download every file and check it against GitHub's digest.

.PARAMETER OutDir
    Output folder. Default: dist/packaging/<version> in the repository, which is cleared first.
    Any other folder must be new or empty.

.PARAMETER ApiBaseUrl
    GitHub API base URL. Only for testing against a mock server.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\fill-manifests.ps1 -Version 1.0.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Version,

    [string] $Repository = 'fetinger01/minimal-pdf',

    [string] $Token = $(if ($env:GH_TOKEN) { $env:GH_TOKEN } else { $env:GITHUB_TOKEN }),

    [switch] $VerifyDownloads,

    [string] $OutDir,

    [string] $ApiBaseUrl = 'https://api.github.com'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if ($PSVersionTable.PSEdition -ne 'Core') {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
}

$Version = $Version.Trim()
if ($Version.StartsWith('v')) { $Version = $Version.Substring(1) }
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
    throw "'$Version' is not a version like 1.0.0 or 1.1.0-rc.1."
}
$tag = "v$Version"

$repoRoot = Split-Path -Parent $PSScriptRoot
$templateRoot = Join-Path $repoRoot 'packaging'
$defaultOutDir = Join-Path (Join-Path (Join-Path $repoRoot 'dist') 'packaging') $Version
if (-not $OutDir) { $OutDir = $defaultOutDir }
# An absolute path from here on: the cmdlets and the [IO.File] calls below resolve a relative one
# against two different current folders.
$OutDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
if ($OutDir.Length -gt 3) { $OutDir = $OutDir.TrimEnd('\') }   # tab completion adds one; a drive root keeps its own
# Only the default folder is cleared without asking. Any other folder must be new or empty, so a
# mistyped -OutDir never empties a folder that holds something else.
if ((Test-Path -LiteralPath $OutDir) -and $OutDir -ne $defaultOutDir -and @(Get-ChildItem -LiteralPath $OutDir -Force).Count -gt 0) {
    throw "$OutDir is not empty. Pass a new or empty folder; only dist\packaging\<version> is cleared automatically."
}

$assetNames = [ordered]@{
    SETUP_X64      = 'MinimalPdf-Setup-x64.exe'
    SETUP_ARM64    = 'MinimalPdf-Setup-arm64.exe'
    PORTABLE_X64   = 'MinimalPdf-portable-x64.zip'
    PORTABLE_ARM64 = 'MinimalPdf-portable-arm64.zip'
}
$userAgent = 'minimal-pdf-fill-manifests'

function Get-Sha256([string] $Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Save-Asset($Asset, [string] $Folder) {
    $path = Join-Path $Folder $Asset.name
    Invoke-WebRequest -Uri $Asset.browser_download_url -OutFile $path -Headers @{ 'User-Agent' = $userAgent } -UseBasicParsing
    return $path
}

function Get-Digest($Asset) {
    # GitHub exposes a SHA-256 for release assets as "sha256:<hex>". Older assets may have none.
    if ($Asset.PSObject.Properties['digest'] -and "$($Asset.digest)" -match '^sha256:([0-9a-fA-F]{64})$') {
        return $Matches[1].ToLowerInvariant()
    }
    return $null
}

# ---- read the release ---------------------------------------------------------------------
$headers = @{
    'Accept'               = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
    'User-Agent'           = $userAgent
}
if ($Token) { $headers['Authorization'] = "Bearer $Token" }
$releaseUrl = "$($ApiBaseUrl.TrimEnd('/'))/repos/$Repository/releases/tags/$tag"
Write-Host "Reading $releaseUrl"
try {
    $release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers -UseBasicParsing
}
catch {
    throw "Could not read release $tag of ${Repository}: $($_.Exception.Message) Publish the draft first; drafts are not visible to this API."
}
if ($release.draft) { throw "Release $tag is still a draft. Publish it first." }

$tempDir = Join-Path ([IO.Path]::GetTempPath()) ('minimal-pdf-fill-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
try {
    # ---- hashes: GitHub's digest, or download and hash ------------------------------------
    $values = [ordered]@{}
    $report = @()
    $missing = @()
    foreach ($key in $assetNames.Keys) {
        $name = $assetNames[$key]
        $asset = @($release.assets | Where-Object { $_.name -eq $name }) | Select-Object -First 1
        if (-not $asset) { $missing += $name; continue }

        $expectedUrl = "https://github.com/$Repository/releases/download/$tag/$name"
        if ($asset.browser_download_url -ne $expectedUrl) {
            Write-Warning "$name is served from $($asset.browser_download_url), not $expectedUrl."
        }

        $digest = Get-Digest $asset
        if ($digest -and -not $VerifyDownloads) {
            $source = 'GitHub digest'
        }
        else {
            $computed = Get-Sha256 (Save-Asset $asset $tempDir)
            if ($digest -and $digest -ne $computed) {
                throw "$name downloads with SHA-256 $computed, but GitHub reports $digest."
            }
            $source = if ($digest) { 'GitHub digest, confirmed by download' } else { 'no digest from GitHub; downloaded and hashed' }
            $digest = $computed
        }
        $values["__SHA256_${key}__"] = $digest
        $values["__URL_${key}__"] = $asset.browser_download_url
        $report += [pscustomobject]@{ File = $name; SHA256 = $digest; Source = $source }
    }
    if ($missing.Count -gt 0) { throw "Release $tag is missing: $($missing -join ', ')." }

    # ---- cross-check SHA256SUMS.txt ------------------------------------------------------
    $sumsAsset = @($release.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' }) | Select-Object -First 1
    if ($sumsAsset) {
        $listed = @{}
        foreach ($line in Get-Content -LiteralPath (Save-Asset $sumsAsset $tempDir)) {
            if ($line -match '^([0-9a-fA-F]{64})\s+\*?(\S.*?)\s*$') { $listed[$Matches[2]] = $Matches[1].ToLowerInvariant() }
        }
        foreach ($key in $assetNames.Keys) {
            $name = $assetNames[$key]
            if (-not $listed.ContainsKey($name)) { throw "SHA256SUMS.txt has no line for $name." }
            if ($listed[$name] -ne $values["__SHA256_${key}__"]) {
                throw "SHA256SUMS.txt lists $($listed[$name]) for $name, but the file's SHA-256 is $($values["__SHA256_${key}__"])."
            }
        }
        Write-Host 'SHA256SUMS.txt agrees with every file.'
    }
    else {
        Write-Warning 'The release has no SHA256SUMS.txt, so the hashes were not cross-checked.'
    }
}
finally {
    Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}

$published = if ($release.published_at -is [DateTime]) { $release.published_at } else { [DateTime]::Parse("$($release.published_at)", [Globalization.CultureInfo]::InvariantCulture) }
$values['__VERSION__'] = $Version
$values['__RELEASE_DATE__'] = $published.ToUniversalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
$values['__RELEASE_URL__'] = "$($release.html_url)"

# ---- fill the templates --------------------------------------------------------------------
function Expand-Template([string] $Source, [string] $Destination, [bool] $UpperCaseHashes) {
    $text = [IO.File]::ReadAllText($Source)
    # Drop the template-only comment lines.
    $text = [regex]::Replace($text, '(?m)^[ \t]*#[ \t]*template:.*\r?\n', '')
    $text = [regex]::Replace($text, '(?m)^[ \t]*<!--[ \t]*template:.*?-->[ \t]*\r?\n', '')
    foreach ($token in $values.Keys) {
        $value = [string] $values[$token]
        if ($UpperCaseHashes -and $token.StartsWith('__SHA256_')) { $value = $value.ToUpperInvariant() }
        $text = $text.Replace($token, $value)
    }
    $left = [regex]::Match($text, '__[A-Z0-9_]+__')
    if ($left.Success) { throw "No value for $($left.Value) in $Source." }
    New-Item -ItemType Directory -Path (Split-Path -Parent $Destination) -Force | Out-Null
    [IO.File]::WriteAllText($Destination, $text, (New-Object System.Text.UTF8Encoding($false)))
    return $Destination
}

if (Test-Path -LiteralPath $OutDir) { Remove-Item -LiteralPath $OutDir -Recurse -Force }
$wingetDir = Join-Path $OutDir (Join-Path 'winget' (Join-Path 'manifests' (Join-Path 'm' (Join-Path 'MinimalSoftware' (Join-Path 'MinimalPDF' $Version)))))
$scoopFile = Join-Path (Join-Path $OutDir 'scoop') 'minimal-pdf.json'
$chocoDir = Join-Path (Join-Path $OutDir 'chocolatey') 'minimal-pdf'

$written = @()
foreach ($name in 'MinimalSoftware.MinimalPDF.yaml', 'MinimalSoftware.MinimalPDF.installer.yaml', 'MinimalSoftware.MinimalPDF.locale.en-US.yaml') {
    $written += Expand-Template (Join-Path (Join-Path $templateRoot 'winget') $name) (Join-Path $wingetDir $name) $true
}
$written += Expand-Template (Join-Path (Join-Path $templateRoot 'scoop') 'minimal-pdf.json') $scoopFile $false
$null = [IO.File]::ReadAllText($scoopFile) | ConvertFrom-Json
$chocoTemplates = Join-Path $templateRoot 'chocolatey'
$written += Expand-Template (Join-Path $chocoTemplates 'minimal-pdf.nuspec') (Join-Path $chocoDir 'minimal-pdf.nuspec') $false
foreach ($name in 'chocolateyInstall.ps1', 'chocolateyUninstall.ps1') {
    $written += Expand-Template (Join-Path (Join-Path $chocoTemplates 'tools') $name) (Join-Path (Join-Path $chocoDir 'tools') $name) $false
}

# ---- report --------------------------------------------------------------------------------
Write-Host ''
Write-Host "Minimal PDF $Version, published $($values['__RELEASE_DATE__'])"
$report | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
Write-Host 'Wrote:'
$written | ForEach-Object { Write-Host "  $_" }
Write-Host ''
Write-Host 'Next, from docs/RELEASING.md section 4:'
Write-Host "  winget      winget validate --manifest `"$wingetDir`""
Write-Host "  Scoop       scoop install `"$scoopFile`""
Write-Host "  Chocolatey  choco pack `"$(Join-Path $chocoDir 'minimal-pdf.nuspec')`" --outputdirectory `"$(Split-Path -Parent $chocoDir)`""
