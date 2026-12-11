#Requires -Version 5.1
<#
.SYNOPSIS
    Packs the published app into out\Overtray_<version>_x64.msix.

.DESCRIPTION
    Stages the publish output, the manifest template (packaging\AppxManifest.xml) and
    packaging\Assets into out\staging, fills in {Version} and {Publisher}, then runs
    makeappx.exe and signtool.exe from the newest installed Windows SDK.

.PARAMETER AppDir
    Publish output directory, relative to the repository root. Ignored with -Dev.

.PARAMETER Version
    Four-part MSIX version, e.g. 1.2.3.0. Required unless -Dev.

.PARAMETER Publisher
    Must equal the signing certificate subject exactly. Defaults to CN=Overtray Dev,
    the subject scripts\new-dev-cert.ps1 creates.

.PARAMETER PfxPath
    Signing certificate file. Relative paths are resolved against the repository root.
    Without it the package is signed with the certificate whose subject equals -Publisher
    from Cert:\CurrentUser\My, where scripts\new-dev-cert.ps1 creates it: no PFX password.

.PARAMETER PfxPassword
    PFX password, with -PfxPath. Leave empty for an unprotected PFX.

.EXAMPLE
    .\packaging\build-msix.ps1 -Dev

.EXAMPLE
    .\packaging\build-msix.ps1 -AppDir out\app -Version 1.2.3.0 -Publisher "CN=Overtray Dev" -Unsigned
#>
[CmdletBinding()]
param(
    [string] $AppDir = 'out/app',
    [string] $Version,
    [string] $Publisher = 'CN=Overtray Dev',
    [string] $PfxPath,
    [string] $PfxPassword,
    [switch] $Unsigned,
    [switch] $Dev
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot

function Resolve-RepoPath([string] $Path) {
    if ([IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path $repoRoot $Path }
}

function Find-SdkTool([string] $Name) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (-not (Test-Path $kits)) {
        throw "$Name.exe not found: '$kits' does not exist. Install the Windows 10/11 SDK."
    }
    $tool = Get-ChildItem -Path $kits -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version] $_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\$Name.exe" } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1
    if (-not $tool) {
        throw "$Name.exe not found under '$kits'. Install the Windows 10/11 SDK."
    }
    return $tool
}

function Assert-FourPartVersion([string] $Value) {
    if ($Value -notmatch '^\d{1,5}\.\d{1,5}\.\d{1,5}\.\d{1,5}$') {
        throw "Version '$Value' must have four numeric parts, e.g. 1.2.3.0."
    }
    foreach ($part in $Value.Split('.')) {
        if ([int] $part -gt 65535) {
            throw "Version '$Value': every part must be between 0 and 65535."
        }
    }
}

if ($Dev) {
    if ($Version) {
        throw 'Do not pass -Version with -Dev; the dev version is derived from the clock.'
    }

    $appDir = Join-Path $repoRoot 'out/dev-app'
    Write-Host "Publishing Debug build to $appDir ..."
    & dotnet publish (Join-Path $repoRoot 'src/Overtray.App') -c Debug -r win-x64 --self-contained -o $appDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    # A dev package only has to be higher than the one installed, and MSIX allows 0-65535
    # per part. 0.0.0.<build> with build = 2-second steps since local midnight (0..43199)
    # grows all day and fits. Two builds inside the same 2 seconds, or the clock moving
    # backwards, still get a higher build than the newest dev package already in out\.
    $build = [int][Math]::Floor((Get-Date).TimeOfDay.TotalSeconds / 2)
    $previous = Get-ChildItem (Join-Path $repoRoot 'out') -Filter 'Overtray_0.0.0.*_x64.msix' -ErrorAction SilentlyContinue |
        ForEach-Object { if ($_.Name -match '^Overtray_0\.0\.0\.(\d+)_x64\.msix$') { [int] $Matches[1] } } |
        Measure-Object -Maximum
    if ($previous.Count -gt 0 -and $previous.Maximum -ge $build) {
        $build = [int] $previous.Maximum + 1
    }
    if ($build -gt 65535) {
        throw 'Dev version overflow: delete the old out\Overtray_0.0.0.*_x64.msix files and build again.'
    }
    $Version = "0.0.0.$build"
}
else {
    if (-not $Version) {
        throw '-Version is required (four parts, e.g. 1.2.3.0), or use -Dev.'
    }
    $appDir = Resolve-RepoPath $AppDir
}

Assert-FourPartVersion $Version

if (-not (Test-Path $appDir)) {
    throw "App directory '$appDir' not found. Publish first: dotnet publish src/Overtray.App -c Release -r win-x64 --self-contained -o $appDir"
}
if (-not (Test-Path (Join-Path $appDir 'Overtray.App.exe'))) {
    throw "Overtray.App.exe not found in '$appDir'; is this the publish output of src/Overtray.App?"
}

$outDir = Join-Path $repoRoot 'out'
$msix = Join-Path $outDir "Overtray_${Version}_x64.msix"
$staging = Join-Path $outDir 'staging'

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging -Force | Out-Null
Copy-Item (Join-Path $appDir '*') $staging -Recurse -Force
Copy-Item (Join-Path $repoRoot 'packaging/Assets') (Join-Path $staging 'Assets') -Recurse -Force

$manifest = [IO.File]::ReadAllText((Join-Path $repoRoot 'packaging/AppxManifest.xml'))
$manifest = $manifest.Replace('{Version}', $Version).Replace('{Publisher}', $Publisher)
[IO.File]::WriteAllText((Join-Path $staging 'AppxManifest.xml'), $manifest, [Text.UTF8Encoding]::new($false))

Write-Host "Packing $Version (publisher: $Publisher)"
$makeappx = Find-SdkTool 'makeappx'
& $makeappx pack /d $staging /p $msix /o
if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE." }

if (-not $Unsigned) {
    $signArguments = @('sign', '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256')
    if ($PfxPath) {
        $PfxPath = Resolve-RepoPath $PfxPath
        if (-not (Test-Path $PfxPath)) {
            throw "PFX '$PfxPath' not found."
        }
        $signArguments += @('/f', $PfxPath)
        if ($PfxPassword) { $signArguments += @('/p', $PfxPassword) }
    }
    else {
        # After new-dev-cert.ps1 -Force the old certificate stays in the store too: the one that
        # expires last is the newest.
        $certificate = Get-ChildItem Cert:\CurrentUser\My |
            Where-Object { $_.Subject -eq $Publisher -and $_.HasPrivateKey } |
            Sort-Object NotAfter -Descending |
            Select-Object -First 1
        if (-not $certificate) {
            throw "No '$Publisher' certificate with a private key in Cert:\CurrentUser\My. Run scripts\new-dev-cert.ps1, pass -PfxPath, or use -Unsigned."
        }
        Write-Host "Signing with $Publisher from Cert:\CurrentUser\My ($($certificate.Thumbprint))"
        $signArguments += @('/s', 'My', '/sha1', $certificate.Thumbprint)
    }
    $signArguments += $msix

    $signtool = Find-SdkTool 'signtool'
    & $signtool @signArguments
    if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE." }
}

Remove-Item $staging -Recurse -Force

Write-Host ''
Write-Host "MSIX: $msix"
if ($Dev -and -not $Unsigned) {
    Write-Host 'Install or upgrade it with:'
    Write-Host "  Add-AppxPackage '$msix'"
}
