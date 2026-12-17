# Copyright (c) NEXUS
# Licensed under the MIT License.

<#
.SYNOPSIS
    Builds the NEXUS MSIX package and signs it with a code signing certificate from the Windows store.

.DESCRIPTION
    Meant for the release PC. The private key never leaves its store: with SSL.com eSigner CKA the key stays in the
    SSL.com cloud and each signature goes through eSigner (it may ask for a confirmation). The publisher of the package
    must be exactly the subject of the certificate, so the manifest is changed for the build and restored afterwards.

.NOTES
    Channel Release (default) builds the final "NEXUS" package (identity Nexus, protocol nexus:, Release tiles) from the
    current commit, in a temporary git worktree, so the working copy is never changed. Channel Dev builds the working
    copy as it is ("NEXUS - Dev").

.EXAMPLE
    .\installers\msix\Build-SignedMsix.ps1 -Thumbprint 7C8D2AD7392BEE58A6B646FC7765131E7ABCED8F -Version 1.0.0.0
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Thumbprint,
    [string]$Platform = "x64",
    [string]$Configuration = "Release",
    [string]$OutputDir = "",
    [string]$TimestampUrl = "http://ts.ssl.com",
    [ValidateSet("Release", "Dev")]
    [string]$Channel = "Release",
    # Package version (four parts), for example 1.0.0.0. Empty keeps the manifest version.
    [string]$Version = "",
    # Signs the package already in OutputDir without building again.
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
if (-not $OutputDir) { $OutputDir = Join-Path $root "artifacts\msix" }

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

function Set-ReleaseIdentity([string]$WorkDir)
{
    $manifestPath = Join-Path $WorkDir "src\Nexus.App\Package.appxmanifest"
    [xml]$xml = Get-Content $manifestPath
    $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $ns.AddNamespace("pkg", "http://schemas.microsoft.com/appx/manifest/foundation/windows10")
    $ns.AddNamespace("uap", "http://schemas.microsoft.com/appx/manifest/uap/windows10")
    $ns.AddNamespace("uap5", "http://schemas.microsoft.com/appx/manifest/uap/windows10/5")
    $xml.Package.Identity.Name = "Nexus"
    $xml.Package.Properties.DisplayName = "NEXUS"
    $xml.Package.Applications.Application.VisualElements.DisplayName = "NEXUS"
    $xml.Package.Applications.Application.VisualElements.DefaultTile.ShortName = "NEXUS"
    $xml.SelectSingleNode("//uap:Extension[@Category='windows.protocol']/uap:Protocol", $ns).SetAttribute("Name", "nexus")
    $xml.SelectSingleNode("//uap5:Extension[@Category='windows.appExecutionAlias']/uap5:AppExecutionAlias/uap5:ExecutionAlias", $ns).SetAttribute("Alias", "nexus.exe")
    $xml.Save($manifestPath)

    $src = Join-Path $WorkDir "src"
    function Update-Text([string[]]$Include, [string]$Pattern, [string]$Replacement)
    {
        Get-ChildItem $src -Include $Include -Recurse -File | ForEach-Object {
            $bytes = [IO.File]::ReadAllBytes($_.FullName)
            $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
            $text = [IO.File]::ReadAllText($_.FullName)
            if ($text -match $Pattern) { [IO.File]::WriteAllText($_.FullName, ($text -replace $Pattern, $Replacement), [Text.UTF8Encoding]::new($bom)) }
        }
    }
    Update-Text @("*.csproj", "*.appxmanifest", "*.xaml") "Assets\\AppTiles\\Dev" "Assets\AppTiles\Release"
    Update-Text @("*.cs", "*.cpp") "files-dev" "nexus"
    Update-Text @("*.cs") "cd_app_env_placeholder" "SideloadStable"

    # Keep only the Release tiles in the package.
    foreach ($folder in @("Dev", "Preview")) { Remove-Item (Join-Path $src "Nexus.App\Assets\AppTiles\$folder") -Recurse -Force }
}

if (-not $SkipBuild)
{
    if (Test-Path $OutputDir) { Remove-Item $OutputDir -Recurse -Force }

    # Release builds the current commit in a temporary worktree; Dev builds the working copy.
    $work = $root
    if ($Channel -eq "Release")
    {
        $work = Join-Path ([IO.Path]::GetTempPath()) "nexus-release-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
        git -C $root worktree add --detach $work HEAD
        if ($LASTEXITCODE -ne 0) { throw "git worktree add failed." }
    }
    $workManifest = Join-Path $work "src\Nexus.App\Package.appxmanifest"
    $backup = "$workManifest.bak"
    Copy-Item $workManifest $backup -Force
    try
    {
        if ($Channel -eq "Release") { Set-ReleaseIdentity $work }

        [xml]$xml = Get-Content $workManifest
        $xml.Package.Identity.Publisher = $cert.Subject
        if ($Version) { $xml.Package.Identity.Version = $Version }
        $xml.Save($workManifest)
        Write-Host "Package: $($xml.Package.Identity.Name) $($xml.Package.Identity.Version) ($Channel)"

        msbuild (Join-Path $work "Files.slnx") -restore -p:Configuration=$Configuration -p:Platform=$Platform -v:quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw "Solution build failed." }

        msbuild (Join-Path $work "src\Nexus.App\Nexus.App.csproj") -t:Build -p:Configuration=$Configuration -p:Platform=$Platform `
            -p:AppxPackageDir="$OutputDir\" -p:AppxBundle=Never -p:GenerateAppxPackageOnBuild=true `
            -p:UapAppxPackageBuildMode=SideloadOnly -p:AppxPackageSigningEnabled=false -v:quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw "Package build failed." }
    }
    finally
    {
        if ($work -eq $root) { Move-Item $backup $workManifest -Force }
        else { git -C $root worktree remove --force $work }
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
