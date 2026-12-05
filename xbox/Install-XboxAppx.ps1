# SPDX-License-Identifier: GPL-3.0-only
# Install Orpheon on an Xbox Dev Mode console via Device Portal.
# Run this on a PC that can reach the console (same LAN), not from a cloud agent.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $PortalUrl,

    [Parameter(Mandatory = $true)]
    [string] $Username,

    [Parameter(Mandatory = $true)]
    [SecureString] $Password,

    [string] $PackageDirectory = (Join-Path $PSScriptRoot 'dist'),

    [string] $AppxPath,

    [switch] $SkipDependencies
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
# Dev Mode portals use a self-signed certificate.
if (-not ([System.Management.Automation.PSTypeName]'TrustAllCertsPolicy').Type) {
    Add-Type @"
using System.Net;
using System.Security.Cryptography.X509Certificates;
public class TrustAllCertsPolicy : ICertificatePolicy {
  public bool CheckValidationResult(ServicePoint sp, X509Certificate cert, WebRequest req, int problem) { return true; }
}
"@
}
[System.Net.ServicePointManager]::CertificatePolicy = New-Object TrustAllCertsPolicy

$PortalUrl = $PortalUrl.TrimEnd('/')
$cred = New-Object System.Management.Automation.PSCredential ($Username, $Password)

if (-not $AppxPath) {
    $packages = @(Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -eq '.appx' -and $_.FullName -notmatch '[\\/]Dependencies[\\/]' })
    if ($packages.Count -ne 1) {
        throw "Pass -AppxPath or put exactly one Orpheon APPX under $PackageDirectory (found $($packages.Count))."
    }
    $AppxPath = $packages[0].FullName
}
if (-not (Test-Path -LiteralPath $AppxPath)) {
    throw "APPX not found: $AppxPath"
}

$files = New-Object System.Collections.Generic.List[string]
if (-not $SkipDependencies) {
    $depDir = Join-Path (Split-Path -Parent $AppxPath) 'Dependencies\x64'
    if (Test-Path -LiteralPath $depDir) {
        Get-ChildItem -LiteralPath $depDir -Filter '*.appx' | ForEach-Object { $files.Add($_.FullName) }
    }
}
$files.Add((Resolve-Path -LiteralPath $AppxPath).Path)

Write-Host "Portal: $PortalUrl"
Write-Host "Installing $($files.Count) package(s)…"

# Device Portal: POST /api/app/packagemanager/package with multipart APPX parts.
$boundary = [guid]::NewGuid().ToString('N')
$bodyStream = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.StreamWriter($bodyStream)
foreach ($path in $files) {
    $name = Split-Path -Leaf $path
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $writer.Write("--$boundary`r`n")
    $writer.Write("Content-Disposition: form-data; name=`"file`"; filename=`"$name`"`r`n")
    $writer.Write("Content-Type: application/octet-stream`r`n`r`n")
    $writer.Flush()
    $bodyStream.Write($bytes, 0, $bytes.Length)
    $writer.Write("`r`n")
}
$writer.Write("--$boundary--`r`n")
$writer.Flush()
$body = $bodyStream.ToArray()

$packageName = [uri]::EscapeDataString((Split-Path -Leaf $AppxPath))
$uri = "$PortalUrl/api/app/packagemanager/package?package=$packageName"
Invoke-RestMethod -Uri $uri -Method Post -Credential $cred -ContentType "multipart/form-data; boundary=$boundary" -Body $body | Out-Host
Write-Host "Done. Launch Orpheon from Dev Home on the console."
