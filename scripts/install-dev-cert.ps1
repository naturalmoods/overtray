#Requires -Version 5.1
<#
.SYNOPSIS
    Trusts the dev signing certificate for the current machine.

.DESCRIPTION
    Imports overtray-dev.cer into Cert:\LocalMachine\TrustedPeople, which is where
    Windows looks for the publisher of a sideloaded MSIX. Needs administrator rights.
    Run scripts/new-dev-cert.ps1 first.

.PARAMETER CerPath
    Certificate to import. Defaults to overtray-dev.cer in the repository root.
#>
[CmdletBinding()]
param(
    [string] $CerPath
)

$ErrorActionPreference = 'Stop'

if (-not $CerPath) {
    $CerPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'overtray-dev.cer'
}

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    throw 'Administrator rights are required. Start a new PowerShell with "Run as administrator" and run this script again.'
}

if (-not (Test-Path $CerPath)) {
    throw "Certificate '$CerPath' not found. Run scripts\new-dev-cert.ps1 first."
}

$imported = Import-Certificate -FilePath $CerPath -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople'

Write-Host "Imported into LocalMachine\TrustedPeople:"
$imported | Format-List Subject, Thumbprint, NotAfter
