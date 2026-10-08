$ErrorActionPreference = 'Stop'

# template: scripts/fill-manifests.ps1 fills every __TOKEN__ from the published GitHub Release.
$urlX64        = '__URL_SETUP_X64__'
$checksumX64   = '__SHA256_SETUP_X64__'
$urlArm64      = '__URL_SETUP_ARM64__'
$checksumArm64 = '__SHA256_SETUP_ARM64__'

$packageName = if ($env:ChocolateyPackageName) { $env:ChocolateyPackageName } else { 'minimal-pdf' }
$installArgs = @{
    PackageName    = $packageName
    FileType       = 'exe'
    SilentArgs     = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
    ValidExitCodes = @(0)
}

function Test-Arm64Windows {
    # The Session Manager value names the machine's own processor even when this script runs
    # in an x64 process under emulation, where PROCESSOR_ARCHITECTURE reports AMD64.
    $key = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
    $native = (Get-ItemProperty -LiteralPath $key -Name 'PROCESSOR_ARCHITECTURE' -ErrorAction SilentlyContinue).PROCESSOR_ARCHITECTURE
    return ($native -eq 'ARM64') -or ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') -or ($env:PROCESSOR_ARCHITEW6432 -eq 'ARM64')
}

if (-not [Environment]::Is64BitOperatingSystem) {
    throw 'Minimal PDF needs 64-bit Windows on an x64 or Arm64 processor.'
}

# The installer sets Minimal PDF up for the account it runs as and for nobody else. Run as the
# system account, it would report success and leave the people who use the PC without the app.
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if ($identity.IsSystem) {
    throw 'Minimal PDF installs for one user account. Run choco from the account that will use it, not as SYSTEM.'
}
Write-Host "Installing Minimal PDF for $($identity.Name) only."

if (Test-Arm64Windows) {
    # Chocolatey's helpers only choose between 32-bit and 64-bit URLs, so fetch the Arm64
    # installer explicitly, checksum-verified, outside the package folder so it gets no shim.
    $downloadDir = Join-Path $env:TEMP "chocolatey\$packageName"
    New-Item -ItemType Directory -Path $downloadDir -Force | Out-Null
    $installer = Get-ChocolateyWebFile -PackageName $packageName `
        -FileFullPath (Join-Path $downloadDir 'MinimalPdf-Setup-arm64.exe') `
        -Url $urlArm64 -Url64bit $urlArm64 `
        -Checksum $checksumArm64 -ChecksumType 'sha256' `
        -Checksum64 $checksumArm64 -ChecksumType64 'sha256'
    try {
        Install-ChocolateyInstallPackage @installArgs -File $installer
    }
    finally {
        Remove-Item -LiteralPath $installer -Force -ErrorAction SilentlyContinue
    }
}
else {
    Install-ChocolateyPackage @installArgs -Url64bit $urlX64 -Checksum64 $checksumX64 -ChecksumType64 'sha256'
}
