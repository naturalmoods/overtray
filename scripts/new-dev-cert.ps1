#Requires -Version 5.1
<#
.SYNOPSIS
    Creates the self-signed code-signing certificate used for local dev packages.

.DESCRIPTION
    Creates "CN=Overtray Dev" in Cert:\CurrentUser\My and exports
    overtray-dev.pfx (private key, for signing) and overtray-dev.cer (public key, for
    trusting) next to this script's parent folder, i.e. the repository root.
    packaging/build-msix.ps1 signs with the certificate straight from that store, without a
    password; the PFX is only needed to sign on another PC (build-msix.ps1 -PfxPath).

    The PFX is ignored by git. Never commit it. Run scripts/install-dev-cert.ps1 once
    as administrator so Windows trusts the certificate for the MSIX.

.PARAMETER PfxPassword
    Password for the PFX. Prompted for twice when omitted.

.PARAMETER Force
    Replace an existing overtray-dev.pfx/overtray-dev.cer. Old packages signed with the
    previous certificate need a reinstall (or at least the new .cer in TrustedPeople).
#>
[CmdletBinding()]
param(
    [Security.SecureString] $PfxPassword,
    [switch] $Force
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$pfxPath = Join-Path $repoRoot 'overtray-dev.pfx'
$cerPath = Join-Path $repoRoot 'overtray-dev.cer'

if ((Test-Path $pfxPath) -and -not $Force) {
    throw "'$pfxPath' already exists. Delete it (and overtray-dev.cer) first, or pass -Force to replace it."
}

function ConvertTo-PlainText([Security.SecureString] $Value) {
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
    try {
        [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    }
    finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
}

if (-not $PfxPassword) {
    $PfxPassword = Read-Host -AsSecureString -Prompt 'PFX password'
    $repeated = Read-Host -AsSecureString -Prompt 'Repeat the PFX password'
    $plain = ConvertTo-PlainText $PfxPassword
    if ($plain -cne (ConvertTo-PlainText $repeated)) {
        throw 'The passwords do not match.'
    }
    # Export-PfxCertificate cannot write an unprotected PFX.
    if ($plain.Length -eq 0) {
        throw 'The PFX password must not be empty.'
    }
}

Write-Host 'Creating CN=Overtray Dev in Cert:\CurrentUser\My ...'
$cert = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject 'CN=Overtray Dev' `
    -CertStoreLocation 'Cert:\CurrentUser\My' `
    -KeyAlgorithm RSA -KeyLength 2048 `
    -KeyExportPolicy Exportable `
    -NotAfter (Get-Date).AddYears(3)

Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $PfxPassword | Out-Null
Export-Certificate -Cert $cert -FilePath $cerPath -Type CERT | Out-Null

Write-Host ''
Write-Host "Private key, for signing: $pfxPath (ignored by git)"
Write-Host "Public key, for trusting: $cerPath"
Write-Host ''
Write-Host 'Next steps:'
Write-Host '  1. In an elevated PowerShell: .\scripts\install-dev-cert.ps1'
Write-Host '  2. Build and install a package: .\packaging\build-msix.ps1 -Dev'
