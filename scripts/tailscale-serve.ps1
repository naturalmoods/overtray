#Requires -Version 5.1
<#
.SYNOPSIS
    Exposes Overtray's local web server (127.0.0.1:47800) on the tailnet over HTTPS.

.DESCRIPTION
    Runs "tailscale serve", which terminates HTTPS with the machine's ts.net certificate
    and forwards only tailnet traffic to the loopback port. Never uses "tailscale funnel":
    funnel would publish the PC to the public internet.

    Needs MagicDNS and HTTPS certificates enabled in the Tailscale admin console
    (DNS page). If Tailscale reports an access error, run from an elevated terminal.

.PARAMETER Reset
    Removes the serve configuration instead of creating it.
#>
[CmdletBinding()]
param([switch] $Reset)

$ErrorActionPreference = 'Stop'

$tailscale = Get-Command tailscale -ErrorAction SilentlyContinue
if (-not $tailscale) {
    throw 'The tailscale CLI was not found in PATH. Install Tailscale for Windows, sign in, then open a new terminal.'
}

function Invoke-Tailscale([string[]] $Arguments) {
    & $tailscale.Source @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "tailscale $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

if ($Reset) {
    Invoke-Tailscale @('serve', 'reset')
    Invoke-Tailscale @('serve', 'status')
    return
}

$statusJson = (& $tailscale.Source status --json) -join "`n"
if ($LASTEXITCODE -ne 0) {
    throw "tailscale status failed with exit code $LASTEXITCODE."
}
$status = $statusJson | ConvertFrom-Json
if ($status.BackendState -ne 'Running') {
    throw "Tailscale is not connected (state: '$($status.BackendState)'). Start it and sign in to the tailnet first."
}

Invoke-Tailscale @('serve', '--bg', 'http://127.0.0.1:47800')
Invoke-Tailscale @('serve', 'status')
