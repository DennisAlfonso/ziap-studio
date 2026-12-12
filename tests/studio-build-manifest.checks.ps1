#requires -Version 7.6
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$generator = Join-Path $PSScriptRoot '../scripts/New-StudioBuildManifest.ps1'
$schema = Join-Path $PSScriptRoot '../distribution/ziap-studio-builds/manifest.schema.json'
$baselinePath = Join-Path $PSScriptRoot '../distribution/ziap-studio-builds/manifest.json'
$fixtureParent = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../.codex-temp/studio-manifest-tests'))
$fixtureRoot = Join-Path $fixtureParent ([Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixtureRoot) | Out-Null
$rsa = $null
$checks = 0

function Assert-True([bool] $Condition, [string] $Message) {
    if (!$Condition) { throw $Message }
    $script:checks++
}

function Assert-Rejected([scriptblock] $Action, [string] $ExpectedMessage) {
    $caught = $null
    try { & $Action | Out-Null } catch { $caught = $_ }
    if ($null -eq $caught -or $caught.Exception.Message -notmatch $ExpectedMessage) {
        throw "Rifiuto atteso: $ExpectedMessage; ricevuto: $caught"
    }
    $script:checks++
}

function New-FixtureZip(
    [string] $Path,
    [string] $Root = 'Studio-1.2.3',
    [string] $Version = '1.2.3',
    [string] $Rid = 'win-x64',
    [string] $ExtraEntry = ''
) {
    $stream = [IO.File]::Open($Path, 'CreateNew', 'ReadWrite', 'None')
    $archive = [IO.Compression.ZipArchive]::new($stream, 'Create')
    try {
        # Backslashes exercise the layout of the existing Windows ZIP.
        $prefix = if ($Root) { "$Root\" } else { '' }
        $deps = @{ runtimeTarget = @{ name = ".NETCoreApp,Version=v8.0/$Rid" }; libraries = @{ "ZiapStudio/$Version" = @{ type = 'project' } } } | ConvertTo-Json -Depth 5
        $files = [ordered]@{
            "${prefix}ZiapStudio.exe" = 'fixture executable'
            "${prefix}ZiapStudio.dll" = 'fixture assembly'
            "${prefix}ZiapStudio.deps.json" = $deps
        }
        foreach ($file in $files.GetEnumerator()) {
            $writer = [IO.StreamWriter]::new($archive.CreateEntry($file.Key).Open())
            try { $writer.Write($file.Value) } finally { $writer.Dispose() }
        }
        if ($ExtraEntry) {
            $writer = [IO.StreamWriter]::new($archive.CreateEntry($ExtraEntry).Open())
            try { $writer.Write('extra') } finally { $writer.Dispose() }
        }
    }
    finally { $archive.Dispose(); $stream.Dispose() }
    return $Path
}

try {
    $baselineJson = Get-Content -LiteralPath $baselinePath -Raw
    Assert-True (Test-Json -Json $baselineJson -SchemaFile $schema) 'Il manifest iniziale non è conforme allo schema.'
    $baseline = $baselineJson | ConvertFrom-Json -AsHashtable
    $realZip = Join-Path $PSScriptRoot "../artifacts/$($baseline.packages[0].fileName)"
    if (Test-Path -LiteralPath $realZip) {
        Assert-True ((Get-FileHash -LiteralPath $realZip -Algorithm SHA256).Hash.ToLowerInvariant() -eq $baseline.packages[0].sha256) 'Checksum dello ZIP reale errato.'
        Assert-True ((Get-Item -LiteralPath $realZip).Length -eq $baseline.packages[0].size) 'Dimensione dello ZIP reale errata.'
    }

    $packagePath = New-FixtureZip (Join-Path $fixtureRoot 'Studio.zip')
    $arguments = @{
        PackagePath = $packagePath
        Build = 5
        ReleaseNotes = 'Verifica della release'
        PublishedAt = [DateTimeOffset]'2026-12-06T12:00:00+01:00'
        OutputDirectory = (Join-Path $fixtureRoot 'output')
    }
    $result = & $generator @arguments
    $originalBytes = [IO.File]::ReadAllBytes($result.ManifestPath)
    $manifest = Get-Content -LiteralPath $result.ManifestPath -Raw | ConvertFrom-Json -AsHashtable
    Assert-True ($manifest.version -eq '1.2.3') 'La versione deve provenire dallo ZIP, non dal progetto corrente.'
    Assert-True (([DateTimeOffset]$manifest.publishedAt) -eq [DateTimeOffset]'2026-12-06T11:00:00Z') 'La data deve essere convertita in UTC.'
    Assert-True ($manifest.packages[0].archiveRoot -eq 'Studio-1.2.3') 'Cartella radice dello ZIP errata.'
    Assert-True ($result.StorageObject -eq 'ziap_main_storage/ziap-studio-builds/releases/5/win-x64/Studio.zip') 'Percorso Storage errato.'
    Assert-True ((Get-FileHash -LiteralPath $result.PackagePath).Hash -eq (Get-FileHash -LiteralPath $packagePath).Hash) 'Il pacchetto preparato deve essere identico allo ZIP sorgente.'
    Assert-True ((Get-FileHash -LiteralPath $result.ManifestPath).Hash -eq (Get-FileHash -LiteralPath (Join-Path $arguments.OutputDirectory 'releases/5/manifest.json')).Hash) 'Il catalogo deve conservare il manifest della release.'
    $null = & $generator @arguments
    Assert-True ([Convert]::ToBase64String([IO.File]::ReadAllBytes($result.ManifestPath)) -eq [Convert]::ToBase64String($originalBytes)) 'La rigenerazione con gli stessi parametri deve preservare i byte.'

    $lowerBuild = $arguments.Clone(); $lowerBuild.Build = 4
    Assert-Rejected { & $generator @lowerBuild } 'build non può diminuire'
    $changedPackage = $arguments.Clone()
    $changedPackage.PackagePath = New-FixtureZip (Join-Path $fixtureRoot 'Changed.zip') -Version '1.2.4'
    Assert-Rejected { & $generator @changedPackage } 'build esiste già con pacchetti differenti'
    Assert-True ([Convert]::ToBase64String([IO.File]::ReadAllBytes($result.ManifestPath)) -eq [Convert]::ToBase64String($originalBytes)) 'Un rifiuto non deve modificare il manifest precedente.'
    $wrongRid = $arguments.Clone(); $wrongRid.Rid = 'win-arm64'
    Assert-Rejected { & $generator @wrongRid } 'architettura richiesta'

    foreach ($badEntry in @('../escape.txt', 'C:/escape.txt', 'Studio-1.2.3/../escape.txt', 'Studio-1.2.3/NUL.txt', 'Studio-1.2.3/ziapstudio.EXE')) {
        $badArguments = $arguments.Clone()
        $badArguments.PackagePath = New-FixtureZip (Join-Path $fixtureRoot "Bad-$([Guid]::NewGuid().ToString('N')).zip") -ExtraEntry $badEntry
        Assert-Rejected { & $generator @badArguments } 'Percorso ZIP (non sicuro|duplicato)'
    }
    $prerelease = $arguments.Clone()
    $prerelease.PackagePath = New-FixtureZip (Join-Path $fixtureRoot 'Preview.zip') -Root '' -Version '1.3.0-beta.1'
    $prerelease.OutputDirectory = Join-Path $fixtureRoot 'preview'
    Assert-Rejected { & $generator @prerelease } 'canale preview'
    $prerelease.Channel = 'preview'
    $previewResult = & $generator @prerelease
    $preview = Get-Content -LiteralPath $previewResult.ManifestPath -Raw | ConvertFrom-Json -AsHashtable
    Assert-True ($preview.channel -eq 'preview' -and $preview.packages[0].archiveRoot -eq '') 'Lo ZIP senza radice deve essere supportato anche per preview.'
    Assert-True ($previewResult.ManifestPath.EndsWith([IO.Path]::Combine('channels', 'preview.json'))) 'Il canale preview deve avere un manifest separato.'

    foreach ($change in @(
        { param($value) $value.packages[0].sha256 = 'invalid' },
        { param($value) $value.packages += $value.packages[0] },
        { param($value) $value.packages[0].archiveRoot = '../outside' },
        { param($value) $value.packages[0].fileName = '../Studio.zip' },
        { param($value) $value.version = '0.3A' },
        { param($value) $value.version = '1.2.3-01' },
        { param($value) $value.publishedAt = '2026-12-06T12:00:00+01:00' }
    )) {
        $invalid = $baselineJson | ConvertFrom-Json -AsHashtable
        & $change $invalid
        Assert-True (!(Test-Json -Json ($invalid | ConvertTo-Json -Depth 10) -SchemaFile $schema -ErrorAction SilentlyContinue)) 'Lo schema deve rifiutare i metadati non validi.'
    }

    $rsa = [Security.Cryptography.RSA]::Create(3072)
    $keyPath = Join-Path $fixtureRoot 'ephemeral-test-key.pem'
    [IO.File]::WriteAllText($keyPath, $rsa.ExportPkcs8PrivateKeyPem())
    $signedArguments = $arguments.Clone()
    $signedArguments.OutputDirectory = Join-Path $fixtureRoot 'signed'
    $signedArguments.SigningKeyPath = $keyPath
    $signedArguments.KeyId = 'test-key'
    $signedResult = & $generator @signedArguments
    $signedBytes = [IO.File]::ReadAllBytes($signedResult.ManifestPath)
    $signature = Get-Content -LiteralPath (Join-Path $signedArguments.OutputDirectory 'manifest.json.sig') -Raw | ConvertFrom-Json
    Assert-True $signedResult.Signed 'Firma non generata.'
    Assert-True ($signature.manifestSha256 -eq [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($signedBytes)).ToLowerInvariant()) 'Hash del manifest firmato errato.'
    $signatureBytes = [Convert]::FromBase64String($signature.signature)
    Assert-True ($rsa.VerifyData($signedBytes, $signatureBytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)) 'Firma RSA-PSS non verificabile.'
    $signedBytes[0] = $signedBytes[0] -bxor 1
    Assert-True (!$rsa.VerifyData($signedBytes, $signatureBytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)) 'Una modifica al manifest deve invalidare la firma.'
    $unsignedArguments = $arguments.Clone(); $unsignedArguments.OutputDirectory = $signedArguments.OutputDirectory
    Assert-Rejected { & $generator @unsignedArguments } 'manifest firmato'

    Write-Output "$checks verifiche superate: schema, pacchetto, immutabilità, percorsi ZIP e firma."
}
finally {
    if ($null -ne $rsa) { $rsa.Dispose() }
    $resolvedFixtureRoot = [IO.Path]::GetFullPath($fixtureRoot)
    if (!$resolvedFixtureRoot.StartsWith($fixtureParent + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Percorso temporaneo fuori dalla directory consentita.'
    }
    if (Test-Path -LiteralPath $resolvedFixtureRoot) { Remove-Item -LiteralPath $resolvedFixtureRoot -Recurse -Force }
}
