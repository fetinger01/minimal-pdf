<#
.SYNOPSIS
    Installs Minimal PDF silently, checks what the installer wrote, opens a PDF with the installed
    program, uninstalls while that window is still open, and checks that nothing is left.

.DESCRIPTION
    Meant for a machine that can be thrown away, such as a CI runner, a container or a virtual machine:
    it installs and removes Minimal PDF for the current user.

.PARAMETER WithoutRuntime
    For a machine that never had the .NET Desktop Runtime 10. Setup then has to download and run
    Microsoft's runtime installer, which needs an elevated shell, and the test checks that it did.

.PARAMETER NoWindow
    Skip opening a PDF, for a machine without a desktop such as a Server Core container.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test-install.ps1 -Setup dist\release\MinimalPdf-Setup-x64.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Setup,

    [switch] $WithoutRuntime,

    [switch] $NoWindow
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$Setup = (Resolve-Path -LiteralPath $Setup).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ("minimal-pdf-install-test-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $work -Force | Out-Null
$appDir = Join-Path $env:LOCALAPPDATA 'Programs\Minimal PDF'
$exe = Join-Path $appDir 'MinimalPdf.exe'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Minimal PDF.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{5361DD15-1105-41BF-8FE2-C65D8DE5349B}_is1'
$progId = 'HKCU:\Software\Classes\MinimalSoftware.MinimalPDF'
$applicationKey = 'HKCU:\Software\Classes\Applications\MinimalPdf.exe'
$capabilities = 'HKCU:\Software\MinimalSoftware\MinimalPDF'
$failures = New-Object System.Collections.Generic.List[string]

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    $line = if ($Ok) { "PASS  $What" } else { "FAIL  $What" }
    if ($Detail) { $line += "  [$Detail]" }
    Write-Host $line
    if (-not $Ok) { $failures.Add($What) }
}

function Test-ValueName([string] $Key, [string] $Name) {
    $item = Get-Item -LiteralPath $Key -ErrorAction SilentlyContinue
    return [bool] ($item -and ($item.Property -contains $Name))
}

# absent, empty, or in use: whether a registry key is there, and whether it holds anything
function Get-KeyState([string] $Key) {
    $item = Get-Item -LiteralPath $Key -ErrorAction SilentlyContinue
    if (-not $item) { return 'absent' }
    if ($item.SubKeyCount -eq 0 -and $item.ValueCount -eq 0) { return 'empty' }
    return 'in use'
}

function Get-Value([string] $Key, [string] $Name) {
    $item = Get-ItemProperty -LiteralPath $Key -ErrorAction SilentlyContinue
    if ($item -and $item.PSObject.Properties[$Name]) { return $item.PSObject.Properties[$Name].Value }
    return $null
}

# A one-page PDF with a space in its name, to prove the Open with command quotes the path.
function New-TestPdf([string] $Path) {
    $content = 'BT /F1 24 Tf 72 700 Td (Install test) Tj ET'
    $objects = @(
        '<< /Type /Catalog /Pages 2 0 R >>',
        '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
        '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>',
        "<< /Length $($content.Length) >>`nstream`n$content`nendstream",
        '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>'
    )
    $text = "%PDF-1.4`n"
    $offsets = @()
    for ($i = 0; $i -lt $objects.Count; $i++) {
        $offsets += $text.Length
        $text += "$($i + 1) 0 obj`n$($objects[$i])`nendobj`n"
    }
    $xref = $text.Length
    $text += "xref`n0 $($objects.Count + 1)`n0000000000 65535 f `n"
    foreach ($offset in $offsets) { $text += ('{0:D10} 00000 n ' -f $offset) + "`n" }
    $text += "trailer`n<< /Size $($objects.Count + 1) /Root 1 0 R >>`nstartxref`n$xref`n%%EOF`n"
    [IO.File]::WriteAllText($Path, $text, [Text.Encoding]::ASCII)
}

function Invoke-AndWait([string] $File, [string[]] $Arguments) {
    $process = Start-Process -FilePath $File -ArgumentList $Arguments -PassThru
    if (-not $process.WaitForExit(15 * 60 * 1000)) {
        $process.Kill()
        throw "$File did not finish within 15 minutes."
    }
    return $process.ExitCode
}

function Show-Log([string] $Path, [int] $Tail = 80) {
    if (Test-Path -LiteralPath $Path) {
        Write-Host "---- last lines of $Path"
        Get-Content -LiteralPath $Path -Tail $Tail | ForEach-Object { Write-Host "    $_" }
    }
}

$viewer = $null
try {
    Write-Host "Setup: $Setup"
    Write-Host "Windows: $([Environment]::OSVersion.VersionString); user $([Security.Principal.WindowsIdentity]::GetCurrent().Name)"
    if (Test-Path -LiteralPath $appDir) { throw "$appDir already exists. This test is for a machine without Minimal PDF." }

    $desktopRuntimes = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App'
    $present = @(Get-ChildItem -LiteralPath $desktopRuntimes -Directory -Filter '10.*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch '-' })
    Write-Host ".NET Desktop Runtime 10 here: $(if ($present.Count) { ($present | ForEach-Object { $_.Name }) -join ', ' } else { 'none' })"
    if ($WithoutRuntime -and $present.Count -gt 0) { throw '-WithoutRuntime is for a machine that never had the .NET Desktop Runtime 10; this one has it.' }
    if (-not $WithoutRuntime -and $present.Count -eq 0) { throw 'This machine has no .NET Desktop Runtime 10. Pass -WithoutRuntime to check that Setup installs it.' }

    # Keys that Setup creates only when they are missing, and that uninstalling must then take away again.
    $sharedKeys = 'HKCU:\Software\Classes\.pdf', 'HKCU:\Software\Classes\Applications', 'HKCU:\Software\MinimalSoftware'
    $before = @{}
    foreach ($key in $sharedKeys) { $before[$key] = Get-KeyState $key }

    # ---- install ----------------------------------------------------------------------------
    $setupLog = Join-Path $work 'setup.log'
    $code = Invoke-AndWait $Setup @('/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$setupLog`"")
    Check 'Setup finishes with exit code 0' ($code -eq 0) "exit code $code"
    $logText = if (Test-Path -LiteralPath $setupLog) { Get-Content -LiteralPath $setupLog -Raw } else { '' }
    if (Test-Path -LiteralPath $setupLog) {
        Write-Host 'What Setup logged about the runtime:'
        Select-String -LiteralPath $setupLog -Pattern 'Runtime|runtime|Running |ownload' | ForEach-Object { Write-Host "    $($_.Line)" }
    }
    if ($WithoutRuntime) {
        Check 'Setup saw that the runtime was missing' ($logText -match 'not found in') ''
        Check 'Setup ran the runtime installer from Microsoft' ($logText -match 'Running .*windowsdesktop-runtime-10-win-') ''
        Check 'Setup found the runtime afterwards' ($logText -match '\.NET Desktop Runtime installed, exit code') ''
        $now = @(Get-ChildItem -LiteralPath $desktopRuntimes -Directory -Filter '10.*' -ErrorAction SilentlyContinue)
        Check 'The runtime is on the machine now' ($now.Count -gt 0) (($now | ForEach-Object { $_.Name }) -join ', ')
    }
    else {
        Check 'Setup found the runtime and downloaded nothing' (($logText -match 'found in') -and ($logText -notmatch 'will be downloaded')) ''
    }

    foreach ($name in 'MinimalPdf.exe', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'unins000.exe') {
        Check "Installed: $name" (Test-Path -LiteralPath (Join-Path $appDir $name))
    }
    $extra = @(Get-ChildItem -LiteralPath $appDir -Force | Where-Object { $_.Name -notin 'MinimalPdf.exe', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'unins000.exe', 'unins000.dat', 'unins000.msg' })
    Check 'Nothing else in the program folder' ($extra.Count -eq 0) (($extra | ForEach-Object { $_.Name }) -join ', ')
    Check 'Start menu shortcut' (Test-Path -LiteralPath $shortcut)

    $command = Get-Value (Join-Path $progId 'shell\open\command') '(default)'
    Check 'Open command of the ProgId' ($command -eq "`"$exe`" `"%1`"") "$command"
    Check 'Offered under Open with for .pdf' (Test-ValueName 'HKCU:\Software\Classes\.pdf\OpenWithProgids' 'MinimalSoftware.MinimalPDF')
    Check 'Application entry for Choose another app' ((Get-Value (Join-Path $applicationKey 'shell\open\command') '(default)') -eq "`"$exe`" `"%1`"")
    Check 'Listed for Settings, Default apps' ((Get-Value 'HKCU:\Software\RegisteredApplications' 'Minimal PDF') -eq 'Software\MinimalSoftware\MinimalPDF\Capabilities')
    Check 'The .pdf default was not taken' (-not (Get-Value 'HKCU:\Software\Classes\.pdf' '(default)')) "$(Get-Value 'HKCU:\Software\Classes\.pdf' '(default)')"
    Check 'Installed apps entry' ((Get-Value $uninstallKey 'DisplayName') -eq 'Minimal PDF') "version $(Get-Value $uninstallKey 'DisplayVersion')"
    $version = (Get-Item -LiteralPath $exe).VersionInfo
    Write-Host "MinimalPdf.exe: product '$($version.ProductName)', version $($version.ProductVersion), $([math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 1)) MB"
    Check 'Product name in the file details' ($version.ProductName -eq 'Minimal PDF') "$($version.ProductName)"

    # ---- open a PDF the way Open with does ---------------------------------------------------
    if (-not $NoWindow) {
        $pdf = Join-Path $work 'install test.pdf'
        New-TestPdf $pdf
        $stamp = (Get-Item -LiteralPath $pdf).LastWriteTimeUtc
        $viewer = Start-Process -FilePath $exe -ArgumentList "`"$pdf`"" -PassThru
        $title = ''
        for ($i = 0; $i -lt 120 -and -not $viewer.HasExited; $i++) {
            Start-Sleep -Milliseconds 500
            $viewer.Refresh()
            $title = $viewer.MainWindowTitle
            if ($title -eq 'install test.pdf') { break }
        }
        Check 'The installed program opens the PDF and names its window after it' ($title -eq 'install test.pdf') "window title '$title', exited: $($viewer.HasExited)"
        if (-not $viewer.HasExited) {
            Check 'The program runs from the install folder' ($viewer.MainModule.FileName -eq $exe) "$($viewer.MainModule.FileName)"
            Write-Host "Private memory with one page open: $([math]::Round($viewer.PrivateMemorySize64 / 1MB)) MB"
        }
        Check 'The PDF was not written to' ((Get-Item -LiteralPath $pdf).LastWriteTimeUtc -eq $stamp)
    }

    # ---- uninstall with the window still open ------------------------------------------------
    $uninstallLog = Join-Path $work 'uninstall.log'
    $code = Invoke-AndWait (Join-Path $appDir 'unins000.exe') @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$uninstallLog`"")
    Check 'Uninstall finishes with exit code 0' ($code -eq 0) "exit code $code"
    for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $appDir); $i++) { Start-Sleep -Milliseconds 250 }
    if ($viewer) {
        $viewer.Refresh()
        Check 'Uninstall closed the window it had to remove' $viewer.HasExited
    }
    Check 'The program folder is gone' (-not (Test-Path -LiteralPath $appDir)) (@(Get-ChildItem -LiteralPath $appDir -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }) -join ', ')
    Check 'The Start menu shortcut is gone' (-not (Test-Path -LiteralPath $shortcut))
    foreach ($key in $progId, $applicationKey, $capabilities, $uninstallKey) {
        Check "Removed: $key" (-not (Test-Path -LiteralPath $key))
    }
    Check 'Removed from Open with for .pdf' (-not (Test-ValueName 'HKCU:\Software\Classes\.pdf\OpenWithProgids' 'MinimalSoftware.MinimalPDF'))
    Check 'Removed from Default apps' (-not (Get-Value 'HKCU:\Software\RegisteredApplications' 'Minimal PDF'))
    foreach ($key in $sharedKeys) {
        $now = Get-KeyState $key
        Check "No empty key left, nothing else removed: $key" ($now -ne 'empty' -and ($before[$key] -ne 'in use' -or $now -eq 'in use')) "before: $($before[$key]), now: $now"
    }
    if (Test-Path -LiteralPath $appDir) { Show-Log $uninstallLog }
}
finally {
    # only the window this test opened; a refusal above must not close anyone's own
    if ($viewer -and -not $viewer.HasExited) { try { $viewer.Kill() } catch { } }
}

Write-Host ''
if ($failures.Count -gt 0) {
    Write-Host "$($failures.Count) check(s) failed:"
    $failures | ForEach-Object { Write-Host "  $_" }
    exit 1
}
Write-Host 'Every check passed.'
