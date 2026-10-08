<#
.SYNOPSIS
    Builds the Minimal PDF release files for one architecture.

.DESCRIPTION
    Stage Publish: publishes the app as one framework-dependent MinimalPdf.exe in dist\publish\<arch>.
    Stage Package: builds dist\release\MinimalPdf-portable-<arch>.zip and
                   dist\release\MinimalPdf-Setup-<arch>.exe with Inno Setup 6.
    Stage All:     both, in that order.

    The release workflow runs the two stages separately so it can sign MinimalPdf.exe in between.

    The app project is the single .csproj at the repository root, MinimalPdf.csproj. The build
    sets the assembly name and the product details on the command line, so a release never
    depends on what the project file says.

    Inno Setup 6 comes preinstalled on GitHub's windows-latest image (6.7.1 on the Windows Server
    2025 image of 2026-08-30). On a runner without it, this script installs a pinned 6.x with
    Chocolatey. On your own PC, install Inno Setup 6 or pass -Iscc.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1 -Arch x64 -Version 1.0.0

.EXAMPLE
    pwsh -File scripts\build.ps1 -Arch arm64 -Version 1.0.0 -Stage Publish
#>
[CmdletBinding()]
param(
    [ValidateSet('x64', 'arm64')]
    [string] $Arch = 'x64',

    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string] $Version = '0.0.0-dev',

    [ValidateSet('All', 'Publish', 'Package')]
    [string] $Stage = 'All',

    # The app project. Default: the only .csproj at the repository root.
    [string] $Project,

    # Full path to ISCC.exe. Default: Inno Setup 6 found on this machine.
    [string] $Iscc
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# Chocolatey installs this version when a runner has no Inno Setup 6. Pinned because the
# innosetup package will eventually move to Inno Setup 7.
$InnoSetupVersion = '6.7.1'

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$publishDir = Join-Path (Join-Path $dist 'publish') $Arch
$releaseDir = Join-Path $dist 'release'
$exeName = 'MinimalPdf.exe'

function Reset-Directory([string] $Path) {
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
    New-Item -ItemType Directory -Path $Path -Force | Out-Null
}

function Resolve-Project {
    if ($Project) {
        $path = $Project
        if (-not [System.IO.Path]::IsPathRooted($path)) { $path = Join-Path $root $path }
        if (-not (Test-Path -LiteralPath $path)) { throw "Project not found: $path" }
        return (Resolve-Path -LiteralPath $path).Path
    }
    $found = @(Get-ChildItem -LiteralPath $root -Filter '*.csproj' -File)
    if ($found.Count -eq 0) {
        throw 'No .csproj at the repository root. MinimalPdf.csproj belongs there; docs/RELEASING.md step 1.1 lists the app files.'
    }
    if ($found.Count -gt 1) {
        throw "More than one .csproj at the repository root: $(($found | ForEach-Object { $_.Name }) -join ', '). Pass -Project."
    }
    return $found[0].FullName
}

# The SDK version a dotnet reports, or '' when it has none. A dotnet with a shared folder beside it
# and no sdk folder is a runtime-only install, as Microsoft's runtime installer leaves in Program
# Files; it is not asked, because it would only print that it has no SDK. A launcher or a link
# somewhere on PATH has neither folder beside it and is asked.
function Get-SdkVersion([string] $Dotnet) {
    if (-not (Test-Path -LiteralPath $Dotnet)) { return '' }
    $folder = Split-Path -Parent $Dotnet
    if ((Test-Path -LiteralPath (Join-Path $folder 'shared')) -and -not (Test-Path -LiteralPath (Join-Path $folder 'sdk'))) { return '' }
    $output = @(& $Dotnet --version)
    if ($LASTEXITCODE -ne 0 -or $output.Count -eq 0) { return '' }
    return "$($output[0])".Trim()
}

# The first dotnet that has a .NET 10 SDK or later: the one on PATH, then DOTNET_ROOT, then the
# per-user folder that Microsoft's dotnet-install script uses.
function Resolve-Dotnet {
    $candidates = @()
    $onPath = Get-Command 'dotnet' -ErrorAction SilentlyContinue
    if ($onPath) { $candidates += $onPath.Source }
    if ($env:DOTNET_ROOT) { $candidates += (Join-Path $env:DOTNET_ROOT 'dotnet.exe') }
    if ($env:LOCALAPPDATA) { $candidates += (Join-Path (Join-Path (Join-Path $env:LOCALAPPDATA 'Microsoft') 'dotnet') 'dotnet.exe') }
    $seen = @()
    foreach ($candidate in $candidates) {
        $sdk = Get-SdkVersion $candidate
        $seen += "$candidate ($(if ($sdk) { "SDK $sdk" } else { 'no SDK' }))"
        if ($sdk -match '^(\d+)\.' -and [int] $Matches[1] -ge 10) {
            Write-Host "Using $candidate, SDK $sdk"
            return $candidate
        }
    }
    throw "The .NET 10 SDK was not found. Looked at: $($seen -join '; '). Install it from https://dotnet.microsoft.com/download/dotnet/10.0"
}

function Invoke-Publish {
    $projectPath = Resolve-Project
    $dotnet = Resolve-Dotnet

    Reset-Directory $publishDir
    $publishArgs = @(
        'publish', $projectPath,
        '--configuration', 'Release',
        '--runtime', "win-$Arch",
        '--self-contained', 'false',
        '--output', $publishDir,
        '--nologo',
        '-p:PublishSingleFile=true',
        '-p:AssemblyName=MinimalPdf',
        '-p:Product=Minimal PDF',
        '-p:AssemblyTitle=Minimal PDF',
        '-p:Company=Federico Etinger',
        '-p:Copyright=Copyright (c) 2026 Federico Etinger',
        "-p:Version=$Version",
        '-p:IncludeSourceRevisionInInformationalVersion=false'
    )
    if ($env:GITHUB_ACTIONS -eq 'true') { $publishArgs += '-p:ContinuousIntegrationBuild=true' }

    Write-Host "dotnet $($publishArgs -join ' ')"
    & $dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    $exe = Join-Path $publishDir $exeName
    if (-not (Test-Path -LiteralPath $exe)) { throw "dotnet publish did not produce $exeName in $publishDir." }
    $extra = @(Get-ChildItem -LiteralPath $publishDir -File -Recurse | Where-Object { $_.FullName -ne $exe })
    if ($extra.Count -gt 0) {
        throw "dotnet publish produced files the release would not ship: $(($extra | ForEach-Object { $_.FullName.Substring($publishDir.Length + 1) }) -join ', '). The packages carry MinimalPdf.exe alone, so the app must stay a single-file publish."
    }
    $mb = [math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 1)
    Write-Host "Published $exe, $mb MB"
}

# The major version in an ISCC.exe's file details, or 0 when they carry none. ISCC.exe of
# Inno Setup 6.7.1 reports 0.0.0.0 as both its product version and its file version, so the
# details alone cannot tell version 6 from another.
function Get-InnoSetupMajor([string] $Path) {
    try {
        $info = (Get-Item -LiteralPath $Path).VersionInfo
        foreach ($text in @($info.ProductVersion, $info.FileVersion)) {
            if ("$text".Trim() -match '^(\d+)\.' -and [int] $Matches[1] -gt 0) { return [int] $Matches[1] }
        }
    } catch { }
    return 0
}

function Get-VersionText([string] $Path) {
    try {
        $info = (Get-Item -LiteralPath $Path).VersionInfo
        return "product version '$("$($info.ProductVersion)".Trim())', file version '$("$($info.FileVersion)".Trim())'"
    } catch { return 'no version details' }
}

# A copy counts as version 6 when its details say 6, or when they say nothing and it comes from
# the "Inno Setup 6" uninstall key or sits in a folder named Inno Setup 6.
# With -Report, says why each place it looked did not count.
function Find-InnoSetup6([switch] $Report) {
    $candidates = New-Object System.Collections.Generic.List[string]
    $fromKey = New-Object System.Collections.Generic.List[string]
    $onPath = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($onPath) { $candidates.Add($onPath.Source) }
    $uninstallKeys = @(
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1'
    )
    foreach ($key in $uninstallKeys) {
        $item = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
        if ($item -and $item.PSObject.Properties['InstallLocation'] -and $item.InstallLocation) {
            $candidates.Add((Join-Path $item.InstallLocation 'ISCC.exe'))
            $fromKey.Add((Join-Path $item.InstallLocation 'ISCC.exe'))
        }
    }
    foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, $env:LOCALAPPDATA)) {
        if ($base) {
            $candidates.Add((Join-Path $base 'Inno Setup 6\ISCC.exe'))
            $candidates.Add((Join-Path $base 'Programs\Inno Setup 6\ISCC.exe'))
        }
    }
    foreach ($candidate in $candidates) {
        if (-not $candidate) { continue }
        if (-not (Test-Path -LiteralPath $candidate)) {
            if ($Report) { Write-Host "  not there: $candidate" }
            continue
        }
        $major = Get-InnoSetupMajor $candidate
        $named6 = $fromKey.Contains($candidate) -or (Split-Path -Leaf (Split-Path -Parent $candidate)) -eq 'Inno Setup 6'
        if ($major -eq 6 -or ($major -eq 0 -and $named6)) { return $candidate }
        if ($Report) { Write-Host "  not version 6: $candidate, $(Get-VersionText $candidate)" }
    }
    return $null
}

function Resolve-Iscc {
    if ($Iscc) {
        if (-not (Test-Path -LiteralPath $Iscc)) { throw "ISCC.exe not found at $Iscc." }
        return $Iscc
    }
    $found = Find-InnoSetup6
    if ($found) { return $found }
    if ($env:GITHUB_ACTIONS -eq 'true') {
        Write-Host "Inno Setup 6 was not found on this runner; installing $InnoSetupVersion with Chocolatey."
        # Out-Host sends Chocolatey's text to the log. Without it the text would become part of
        # this function's result, in front of the path.
        & choco install innosetup --version $InnoSetupVersion --yes --no-progress | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "choco install innosetup failed with exit code $LASTEXITCODE." }
        $found = Find-InnoSetup6
        if ($found) { return $found }
    }
    Write-Host 'Looked for ISCC.exe of Inno Setup 6:'
    $null = Find-InnoSetup6 -Report
    throw 'Inno Setup 6 was not found. Install it from https://jrsoftware.org/isdl.php, or pass -Iscc with the full path to ISCC.exe.'
}

function Invoke-Package {
    $exe = Join-Path $publishDir $exeName
    if (-not (Test-Path -LiteralPath $exe)) { throw "$exe is missing. Run the Publish stage first." }
    foreach ($name in 'LICENSE', 'THIRD-PARTY-NOTICES.md') {
        if (-not (Test-Path -LiteralPath (Join-Path $root $name))) { throw "$name is missing from the repository root." }
    }
    New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

    # Portable zip: MinimalPdf.exe and the license texts, all at the root of the zip.
    $stageDir = Join-Path (Join-Path $dist 'stage') "portable-$Arch"
    Reset-Directory $stageDir
    Copy-Item -LiteralPath $exe -Destination $stageDir
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $stageDir 'LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination (Join-Path $stageDir 'THIRD-PARTY-NOTICES.txt')
    $zip = Join-Path $releaseDir "MinimalPdf-portable-$Arch.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zip -CompressionLevel Optimal
    Write-Host "Wrote $zip"

    # Installer. Inno Setup needs a purely numeric version for the file's version resource.
    $isccPath = Resolve-Iscc
    Write-Host "Using $isccPath, $(Get-VersionText $isccPath)"
    $numericVersion = ($Version -split '-', 2)[0]
    $setup = Join-Path $releaseDir "MinimalPdf-Setup-$Arch.exe"
    if (Test-Path -LiteralPath $setup) { Remove-Item -LiteralPath $setup -Force }
    $isccArgs = @(
        "/DArch=$Arch",
        "/DAppVersion=$Version",
        "/DAppVersionNumeric=$numericVersion",
        "/DPublishDir=$publishDir",
        "/DOutputDir=$releaseDir",
        (Join-Path (Join-Path $root 'installer') 'MinimalPdf.iss')
    )
    & $isccPath @isccArgs
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE." }
    if (-not (Test-Path -LiteralPath $setup)) { throw "ISCC did not produce $setup." }
    Write-Host "Wrote $setup"
}

Push-Location $root
try {
    if ($Stage -eq 'All' -or $Stage -eq 'Publish') { Invoke-Publish }
    if ($Stage -eq 'All' -or $Stage -eq 'Package') { Invoke-Package }
}
finally {
    Pop-Location
}
