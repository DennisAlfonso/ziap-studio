#requires -Version 7.6
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PackagePath,
    [Parameter(Mandatory)]
    [ValidateRange(1, 2147483647)]
    [int] $Build,
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string] $ReleaseNotes,
    [ValidateSet('stable', 'preview')]
    [string] $Channel = 'stable',
    [ValidateSet('win-x64', 'win-x86', 'win-arm64')]
    [string] $Rid = 'win-x64',
    [ValidateRange(19041, 2147483647)]
    [int] $MinimumWindowsBuild = 19041,
    [string] $MinimumUpdaterVersion = '1.0.0',
    [DateTimeOffset] $PublishedAt = [DateTimeOffset]::UtcNow,
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/storage/ziap_main_storage/ziap-studio-builds'),
    [string] $SigningKeyPath,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$')]
    [string] $KeyId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([bool]$SigningKeyPath -ne [bool]$KeyId) {
    throw 'SigningKeyPath e KeyId devono essere specificati insieme.'
}
$schemaPath = Join-Path $PSScriptRoot '../distribution/ziap-studio-builds/manifest.schema.json'
$packageFile = Get-Item -LiteralPath $PackagePath
if ($packageFile.PSIsContainer -or $packageFile.Name -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._-]*\.zip$') {
    throw 'PackagePath deve indicare un file .zip con un nome semplice, senza percorsi o URL nel nome.'
}
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
$manifestPath = Join-Path $outputRoot $(if ($Channel -eq 'preview') { 'channels/preview.json' } else { 'manifest.json' })
$signaturePath = $manifestPath + '.sig'
if ((Test-Path -LiteralPath $signaturePath) -and !$SigningKeyPath) {
    throw 'La destinazione contiene un manifest firmato: fornire la chiave per sostituirlo.'
}

$packageStream = [IO.File]::Open($packageFile.FullName, 'Open', 'Read', 'Read')
$rsa = $null
try {
    $archive = [IO.Compression.ZipArchive]::new($packageStream, 'Read', $true)
    try {
        $entries = [Collections.Generic.Dictionary[string, IO.Compression.ZipArchiveEntry]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName.Replace('\', '/')
            $segments = $name.TrimEnd('/').Split('/')
            if ($name.StartsWith('/') -or $name.Contains(':') -or
                ($segments | Where-Object { $_ -in @('', '.', '..') -or $_ -match '[. ]$' -or $_ -match '[<>"|?*\x00-\x1f]' -or $_ -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)' }) -or
                (($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) {
                throw "Percorso ZIP non sicuro: $name"
            }
            if (!$entries.TryAdd($name, $entry)) {
                throw "Percorso ZIP duplicato: $name"
            }
        }
        $executables = @($entries.Keys | Where-Object { $_ -match '(^|/)ZiapStudio\.exe$' })
        if ($executables.Count -ne 1) {
            throw 'Il pacchetto deve contenere esattamente un ZiapStudio.exe.'
        }
        $archiveRoot = $executables[0] -replace '(?i)(^|/)ZiapStudio\.exe$', ''
        if ($archiveRoot.Contains('/')) {
            throw 'Sono supportati ZIP senza cartella radice o con una singola cartella radice.'
        }
        $prefix = if ($archiveRoot) { "$archiveRoot/" } else { '' }
        if ($archiveRoot -and @($entries.Keys | Where-Object { $_ -ne "$archiveRoot/" -and !$_.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) }).Count) {
            throw 'Il pacchetto contiene file esterni alla cartella di ZIAP Studio.'
        }
        $depsPath = "${prefix}ZiapStudio.deps.json"
        if (!$entries.ContainsKey($depsPath) -or !$entries.ContainsKey("${prefix}ZiapStudio.dll")) {
            throw 'Metadati ZiapStudio.deps.json o assembly ZiapStudio.dll mancanti.'
        }
        if ($entries[$depsPath].Length -gt 4MB) { throw 'ZiapStudio.deps.json troppo grande.' }
        $reader = [IO.StreamReader]::new($entries[$depsPath].Open())
        try { $deps = $reader.ReadToEnd() | ConvertFrom-Json -AsHashtable }
        finally { $reader.Dispose() }
        $appLibraries = @($deps.libraries.Keys | Where-Object { $_ -cmatch '^ZiapStudio/' })
        if ($appLibraries.Count -ne 1) { throw 'Versione ZIAP Studio non univoca nei metadati del pacchetto.' }
        $version = $appLibraries[0].Substring('ZiapStudio/'.Length)
        if (!$deps.runtimeTarget.name.EndsWith("/$Rid", [StringComparison]::Ordinal)) {
            throw "Il pacchetto non corrisponde all'architettura richiesta: $Rid."
        }
        if ($Channel -eq 'stable' -and ($version.Split('+')[0]).Contains('-')) {
            throw 'Una versione prerelease deve essere pubblicata nel canale preview.'
        }
    }
    finally { $archive.Dispose() }

    $packageStream.Position = 0
    $sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($packageStream)).ToLowerInvariant()
    $package = [ordered]@{
        rid = $Rid
        format = 'zip'
        fileName = $packageFile.Name
        size = $packageStream.Length
        sha256 = $sha256
        archiveRoot = $archiveRoot
    }
    $manifest = [ordered]@{
        '$schema' = './manifest.schema.json'
        schemaVersion = 1
        appId = 'ziap-studio'
        channel = $Channel
        version = $version
        build = $Build
        publishedAt = $PublishedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture)
        releaseNotes = $ReleaseNotes
        minimumWindowsBuild = $MinimumWindowsBuild
        minimumUpdaterVersion = $MinimumUpdaterVersion
        packages = @($package)
    }
    $json = ($manifest | ConvertTo-Json -Depth 10).Replace("`r`n", "`n") + "`n"
    if (!(Test-Json -Json $json -SchemaFile $schemaPath)) { throw 'Manifest non conforme allo schema v1.' }
    $manifestBytes = [Text.UTF8Encoding]::new($false).GetBytes($json)
    $signatureJson = $null
    if ($SigningKeyPath) {
        $rsa = [Security.Cryptography.RSA]::Create()
        $rsa.ImportFromPem([IO.File]::ReadAllText((Resolve-Path -LiteralPath $SigningKeyPath).Path))
        if ($rsa.KeySize -lt 3072) { throw 'La chiave RSA deve essere di almeno 3072 bit.' }
        $signature = $rsa.SignData($manifestBytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)
        $signatureJson = ([ordered]@{
            schemaVersion = 1
            algorithm = 'RSA-PSS-SHA256'
            keyId = $KeyId
            manifestSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($manifestBytes)).ToLowerInvariant()
            signature = [Convert]::ToBase64String($signature)
        } | ConvertTo-Json).Replace("`r`n", "`n") + "`n"
    }

    if (Test-Path -LiteralPath $manifestPath) {
        $previous = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json -AsHashtable
        if ($previous.appId -ne 'ziap-studio' -or $previous.channel -ne $Channel) {
            throw 'La destinazione contiene un manifest di un altro prodotto o canale.'
        }
        if ($Build -lt $previous.build) { throw 'Il numero build non può diminuire.' }
        if ($Build -eq $previous.build -and ($previous.version -ne $version -or
            ($previous.packages | ConvertTo-Json -Depth 5 -Compress) -cne (@($package) | ConvertTo-Json -Depth 5 -Compress))) {
            throw 'La build esiste già con pacchetti differenti: incrementare Build.'
        }
    }
    $releaseRoot = Join-Path $outputRoot "releases/$Build"
    $archivedManifestPath = Join-Path $releaseRoot 'manifest.json'
    if ((Test-Path -LiteralPath ($archivedManifestPath + '.sig')) -and !$SigningKeyPath) {
        throw 'La build archiviata contiene un manifest firmato: fornire la chiave per sostituirlo.'
    }
    if (Test-Path -LiteralPath $archivedManifestPath) {
        $archived = Get-Content -LiteralPath $archivedManifestPath -Raw | ConvertFrom-Json -AsHashtable
        if ($archived.channel -ne $Channel -or $archived.version -ne $version -or
            ($archived.packages | ConvertTo-Json -Depth 5 -Compress) -cne (@($package) | ConvertTo-Json -Depth 5 -Compress)) {
            throw 'La build archiviata esiste già con pacchetti o canale differenti: incrementare Build.'
        }
    }
    $releaseDirectory = Join-Path $releaseRoot $Rid
    $stagedPackage = Join-Path $releaseDirectory $packageFile.Name
    if (Test-Path -LiteralPath $stagedPackage) {
        if ((Get-FileHash -LiteralPath $stagedPackage -Algorithm SHA256).Hash.ToLowerInvariant() -ne $sha256) {
            throw 'Il pacchetto pubblicato per questa build è immutabile: incrementare Build.'
        }
    }
    else {
        [IO.Directory]::CreateDirectory($releaseDirectory) | Out-Null
        $destinationStream = [IO.File]::Open($stagedPackage, 'CreateNew', 'Write', 'None')
        try {
            $packageStream.Position = 0
            $packageStream.CopyTo($destinationStream)
            $destinationStream.Flush($true)
        }
        finally { $destinationStream.Dispose() }
    }
    Copy-Item -LiteralPath $schemaPath -Destination (Join-Path $outputRoot 'manifest.schema.json') -Force
    Copy-Item -LiteralPath $schemaPath -Destination (Join-Path $releaseRoot 'manifest.schema.json') -Force
    [IO.Directory]::CreateDirectory((Split-Path -Parent $manifestPath)) | Out-Null
    if ($Channel -eq 'preview') {
        Copy-Item -LiteralPath $schemaPath -Destination (Join-Path $outputRoot 'channels/manifest.schema.json') -Force
    }
    [IO.File]::WriteAllBytes($archivedManifestPath, $manifestBytes)
    if ($signatureJson) { [IO.File]::WriteAllText($archivedManifestPath + '.sig', $signatureJson, [Text.UTF8Encoding]::new($false)) }
    # The mutable manifest is written after the immutable package is ready.
    if ($signatureJson) { [IO.File]::WriteAllText($signaturePath, $signatureJson, [Text.UTF8Encoding]::new($false)) }
    [IO.File]::WriteAllBytes($manifestPath, $manifestBytes)

    [pscustomobject]@{
        ManifestPath = $manifestPath
        PackagePath = $stagedPackage
        StorageObject = "ziap_main_storage/ziap-studio-builds/releases/$Build/$Rid/$($packageFile.Name)"
        Version = $version
        Build = $Build
        Sha256 = $sha256
        Signed = [bool]$signatureJson
    }
}
finally {
    if ($null -ne $rsa) { $rsa.Dispose() }
    $packageStream.Dispose()
}
