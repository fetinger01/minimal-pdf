$ErrorActionPreference = 'Stop'

# The Inno Setup AppId shared by the x64 and Arm64 installers, see installer/MinimalPdf.iss.
$uninstallKeyName = '{5361DD15-1105-41BF-8FE2-C65D8DE5349B}_is1'
$packageName = if ($env:ChocolateyPackageName) { $env:ChocolateyPackageName } else { 'minimal-pdf' }

$key = Get-UninstallRegistryKey -SoftwareName 'Minimal PDF' |
    Where-Object { $_.PSChildName -eq $uninstallKeyName } |
    Select-Object -First 1

if (-not $key) {
    Write-Warning 'Minimal PDF is not in the list of installed apps for this account; nothing to uninstall.'
    return
}

Uninstall-ChocolateyPackage -PackageName $packageName `
    -FileType 'exe' `
    -SilentArgs '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' `
    -File $key.UninstallString.Trim('"') `
    -ValidExitCodes @(0)
