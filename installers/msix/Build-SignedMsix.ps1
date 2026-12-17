# Copyright (c) NEXUS
# Licensed under the MIT License.

<#
.SYNOPSIS
    Builds the NEXUS MSIX package and signs it with a code signing certificate from the Windows store.

.DESCRIPTION
    Meant for the release PC. The private key never leaves its store: with SSL.com eSigner CKA the key stays in the
    SSL.com cloud and each signature goes through eSigner (it may ask for a confirmation). The publisher of the package
    must be exactly the subject of the certificate, so the manifest is changed for the build and restored afterwards.

.EXAMPLE
    .\installers\msix\Build-SignedMsix.ps1 -Thumbprint 7C8D2AD7392BEE58A6B646FC7765131E7ABCED8F
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Thumbprint,
    [string]$Platform = "x64",
    [string]$Configuration = "Release",
    [string]$OutputDir = "",
    [string]$TimestampUrl = "http://ts.ssl.com",
    # Signs the package already in OutputDir without building again.
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
if (-not $OutputDir) { $OutputDir = Join-Path $root "artifacts\msix" }
$manifest = Join-Path $root "src\Nexus.App\Package.appxmanifest"
$appProject = Join-Path $root "src\Nexus.App\Nexus.App.csproj"

# The certificate can be in the user or the machine store (eSigner CKA uses the machine store).
$cert = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My |
    Where-Object { $_.Thumbprint -eq $Thumbprint.ToUpperInvariant() } |
    Select-Object -First 1
if (-not $cert) { throw "Certificate $Thumbprint not found. Is eSigner CKA (or the token) connected?" }
if (-not $cert.HasPrivateKey) { throw "Certificate $Thumbprint has no private key on this PC." }
if ($cert.EnhancedKeyUsageList.ObjectId -notcontains "1.3.6.1.5.5.7.3.3") { throw "Certificate $Thumbprint is not a code signing certificate." }
if ($cert.NotAfter -lt (Get-Date)) { throw "Certificate $Thumbprint expired on $($cert.NotAfter)." }
$machineStore = $cert.PSParentPath -like "*LocalMachine*"
Write-Host "Certificate: $($cert.Subject) (expires $($cert.NotAfter))"

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1
if (-not $signtool) { throw "signtool.exe not found (Windows SDK)." }

$backup = "$manifest.bak"
if (-not $SkipBuild)
{
    Copy-Item $manifest $backup -Force
    try
    {
        [xml]$xml = Get-Content $manifest
        $xml.Package.Identity.Publisher = $cert.Subject
        $xml.Save($manifest)

        if (Test-Path $OutputDir) { Remove-Item $OutputDir -Recurse -Force }

        msbuild (Join-Path $root "Files.slnx") -restore -p:Configuration=$Configuration -p:Platform=$Platform -v:quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw "Solution build failed." }

        msbuild $appProject -t:Build -p:Configuration=$Configuration -p:Platform=$Platform `
            -p:AppxPackageDir="$OutputDir\" -p:AppxBundle=Never -p:GenerateAppxPackageOnBuild=true `
            -p:UapAppxPackageBuildMode=SideloadOnly -p:AppxPackageSigningEnabled=false -v:quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw "Package build failed." }
    }
    finally
    {
        Move-Item $backup $manifest -Force
    }
}

# Only the app package: the Windows App SDK packages under Dependencies are already signed by Microsoft.
$packages = Get-ChildItem $OutputDir -Recurse -Filter *.msix | Where-Object { $_.FullName -notmatch '\\Dependencies\\' }
if (-not $packages) { throw "No .msix produced in $OutputDir." }

foreach ($package in $packages)
{
    $storeArgs = if ($machineStore) { @("/sm", "/s", "My") } else { @("/s", "My") }
    & $signtool.FullName sign @storeArgs /sha1 $cert.Thumbprint /fd sha256 /tr $TimestampUrl /td sha256 $package.FullName
    if ($LASTEXITCODE -ne 0) { throw "Signing failed for $($package.Name)." }

    & $signtool.FullName verify /pa $package.FullName
    if ($LASTEXITCODE -ne 0) { throw "Signature check failed for $($package.Name)." }

    Write-Host "Signed: $($package.FullName)"
}
