#requires -Version 7.6
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ReleaseNotes,
    [string] $SigningKeyPath = (Join-Path $env:LOCALAPPDATA 'Zenkaiverse/ZIAP Studio/release-signing/ziap-release-2026-12.pem'),
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$')][string] $KeyId = 'ziap-release-2026-12',
    [ValidateSet('stable','preview')][string] $Channel = 'stable',
    [ValidateSet('win-x64','win-x86','win-arm64')][string] $Rid = 'win-x64',
    [string] $OutputDirectory
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
[xml]$project = Get-Content -LiteralPath (Join-Path $repoRoot 'src/ZiapStudio/ZiapStudio.csproj') -Raw
$version = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$build = [int]$project.SelectSingleNode('/Project/PropertyGroup/StudioBuild').InnerText
if (!(Test-Path -LiteralPath $SigningKeyPath)) { throw 'Chiave privata di rilascio non trovata. Indica SigningKeyPath; la chiave deve rimanere fuori dal repository.' }
$publicKeyPath = Join-Path $repoRoot "src/ZiapStudio.UpdateEngine/Keys/$KeyId.pem"
if (!(Test-Path -LiteralPath $publicKeyPath)) { throw "La chiave pubblica deve essere inclusa nell'updater prima di preparare la release." }
$privateRsa = [Security.Cryptography.RSA]::Create()
$publicRsa = [Security.Cryptography.RSA]::Create()
try {
    $privateRsa.ImportFromPem([IO.File]::ReadAllText($SigningKeyPath))
    $publicRsa.ImportFromPem([IO.File]::ReadAllText($publicKeyPath))
    if ($privateRsa.KeySize -lt 3072 -or [Convert]::ToBase64String($privateRsa.ExportSubjectPublicKeyInfo()) -ne [Convert]::ToBase64String($publicRsa.ExportSubjectPublicKeyInfo())) { throw "La chiave privata non corrisponde alla chiave pubblica incorporata nell'app." }
} finally { $privateRsa.Dispose(); $publicRsa.Dispose() }
$name = "ZIAP-Studio-$version-$Rid"
$artifactDirectory = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $repoRoot 'artifacts' }
$content = Join-Path $artifactDirectory "release-content/$name"
$zip = Join-Path $artifactDirectory "$name.zip"
if ((Test-Path -LiteralPath $content) -or (Test-Path -LiteralPath $zip)) { throw 'Usa una nuova versione/build e una cartella di publish nuova. I pacchetti già preparati non vengono sovrascritti.' }
$platform = switch ($Rid) { 'win-x64' { 'x64' }; 'win-x86' { 'x86' }; 'win-arm64' { 'ARM64' } }
& dotnet publish (Join-Path $repoRoot 'src/ZiapStudio/ZiapStudio.csproj') -c Release -r $Rid --self-contained true "-p:Platform=$platform" -p:WindowsPackageType=None -p:PublishTrimmed=false "-p:StudioBuild=$build" -p:StudioDiagnosticCapture=false -p:ZiapUiSmokeTest=false -o $content
if ($LASTEXITCODE -ne 0) { throw 'Publish di Studio non riuscito.' }
$files = @(Get-ChildItem -LiteralPath $content -Recurse -File | ForEach-Object { [IO.Path]::GetRelativePath($content,$_.FullName).Replace('\','/') }) + 'ziap-installed-files.json'
$inventory = @{schemaVersion=1;files=@($files | Sort-Object)} | ConvertTo-Json -Depth 3
[IO.File]::WriteAllText((Join-Path $content 'ziap-installed-files.json'), $inventory, [Text.UTF8Encoding]::new($false))
Compress-Archive -LiteralPath $content -DestinationPath $zip -CompressionLevel Optimal
& (Join-Path $PSScriptRoot 'New-StudioBuildManifest.ps1') -PackagePath $zip -Build $build -ReleaseNotes $ReleaseNotes -Channel $Channel -SigningKeyPath $SigningKeyPath -KeyId $KeyId -OutputDirectory (Join-Path $artifactDirectory 'storage/ziap_main_storage/ziap-studio-builds')
# This prepares local artifacts only. Upload/deploy is a separate release operation.
