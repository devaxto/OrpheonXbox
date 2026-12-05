# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$programFilesX86 = ${env:ProgramFiles(x86)}
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\amd64\MSBuild.exe' |
    Select-Object -First 1
if (-not $msbuild) {
    throw 'Install Visual Studio 2022 with the UWP workload and MSBuild.'
}

$signTool = Join-Path $programFilesX86 'Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe'
if (-not (Test-Path -LiteralPath $signTool)) {
    throw 'Install Windows SDK 10.0.26100.0, including signing tools.'
}

$project = Join-Path $PSScriptRoot 'Orpheon.Xbox\Orpheon.Xbox.csproj'
$manifest = [xml](Get-Content -Raw (Join-Path $PSScriptRoot 'Orpheon.Xbox\Package.appxmanifest'))
$publisher = $manifest.Package.Identity.Publisher
$buildDirectory = (New-Item -ItemType Directory -Force -Path (
    Join-Path $OutputDirectory ([guid]::NewGuid().ToString('N'))
)).FullName

& $msbuild $project /restore /m /p:Configuration=Release /p:Platform=x64 `
    /p:GenerateAppxPackageOnBuild=true /p:UapAppxPackageBuildMode=SideloadOnly `
    "/p:AppxPackageDir=$buildDirectory/"
if ($LASTEXITCODE -ne 0) {
    throw "MSBuild failed with exit code $LASTEXITCODE."
}

$packages = @(Get-ChildItem -LiteralPath $buildDirectory -Recurse -File |
    Where-Object { $_.Extension -in '.appx', '.msix' -and $_.FullName -notmatch '[\\/]Dependencies[\\/]' })
if ($packages.Count -ne 1) {
    $outputs = Get-ChildItem -LiteralPath $buildDirectory -Recurse -File |
        Select-Object -First 24 -ExpandProperty Name
    throw "Expected one x64 Orpheon package, found $($packages.Count). Build outputs: $($outputs -join ', ')."
}
$package = $packages[0]
if ($package.Extension -eq '.msix') {
    # UWP uses the same package format for .appx and .msix. Use the Xbox Device Portal extension.
    $package = Rename-Item -LiteralPath $package.FullName -NewName ($package.BaseName + '.appx') -PassThru
}

$certificate = New-SelfSignedCertificate -Type Custom -Subject $publisher `
    -KeyUsage DigitalSignature -CertStoreLocation 'Cert:\CurrentUser\My' `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
try {
    & $signTool sign /fd SHA256 /sha1 $certificate.Thumbprint $package.FullName
    if ($LASTEXITCODE -ne 0) {
        throw "APPX signing failed with exit code $LASTEXITCODE."
    }

    $publicCertificate = Join-Path $package.DirectoryName 'Orpheon-Dev.cer'
    Export-Certificate -Cert $certificate -FilePath $publicCertificate | Out-Null
    $repo = Split-Path $PSScriptRoot
    Copy-Item (Join-Path $repo 'LICENSE'), (Join-Path $repo 'THIRD_PARTY_NOTICES.md') -Destination $package.DirectoryName
    Write-Output $package.FullName
}
finally {
    Remove-Item -LiteralPath $certificate.PSPath -DeleteKey
}
