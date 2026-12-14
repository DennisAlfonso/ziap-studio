#requires -Version 7.6
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$fixtureParent = Join-Path $repoRoot '.codex-temp/updater-integration'
$fixtureRoot = Join-Path $fixtureParent ([Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixtureRoot) | Out-Null
$rsa = [Security.Cryptography.RSA]::Create(3072)
$completed = $false
$runs = [Collections.Generic.List[string]]::new()
function Write-Utf8([string] $Path, [string] $Value) { [IO.File]::WriteAllText($Path,$Value,[Text.UTF8Encoding]::new($false)) }
function Wait-File([string] $Path, [int] $Seconds = 60) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    while (!(Test-Path -LiteralPath $Path)) {
        if ([DateTime]::UtcNow -gt $deadline) { throw "Timeout: $Path" }
        Start-Sleep -Milliseconds 150
    }
}
try {
    foreach ($directory in @('Engine','Runner','Harness')) { [IO.Directory]::CreateDirectory((Join-Path $fixtureRoot $directory)) | Out-Null }
    $engineDirectory = Join-Path $fixtureRoot 'Engine'
    Write-Utf8 (Join-Path $engineDirectory 'smoke.pem') $rsa.ExportSubjectPublicKeyInfoPem()
    $engineSources = [Security.SecurityElement]::Escape((Join-Path $repoRoot 'src/ZiapStudio.UpdateEngine/*.cs'))
    Write-Utf8 (Join-Path $engineDirectory 'Engine.csproj') @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><AssemblyName>ZiapStudio.UpdateEngine</AssemblyName></PropertyGroup><ItemGroup><Compile Include="$engineSources"/><EmbeddedResource Include="smoke.pem" LogicalName="ZiapStudio.UpdateEngine.Keys.smoke.pem"/></ItemGroup></Project>
"@
    foreach ($kind in @('Runner','Harness')) {
        $name = if ($kind -eq 'Runner') { 'ZiapStudio.Updater' } else { 'ZiapStudio' }
        $source = if ($kind -eq 'Runner') { Join-Path $repoRoot 'src/ZiapStudio.Updater/Program.cs' } else { Join-Path $PSScriptRoot 'UpdaterHarness/Program.cs' }
        $source = [Security.SecurityElement]::Escape($source)
        Write-Utf8 (Join-Path $fixtureRoot "$kind/$kind.csproj") @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net8.0</TargetFramework><RuntimeIdentifier>win-x64</RuntimeIdentifier><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><AssemblyName>$name</AssemblyName></PropertyGroup><ItemGroup><Compile Include="$source"/><ProjectReference Include="../Engine/Engine.csproj"/></ItemGroup></Project>
"@
    }
    & dotnet publish (Join-Path $fixtureRoot 'Runner/Runner.csproj') -c Release --self-contained true -p:PublishSingleFile=true -o (Join-Path $fixtureRoot 'runner-output') --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Build runner fallita.' }
    & dotnet publish (Join-Path $fixtureRoot 'Harness/Harness.csproj') -c Release --self-contained false -o (Join-Path $fixtureRoot 'harness-output') --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Build harness fallita.' }
    foreach ($scenario in @('success','failure','cancel','interrupted')) {
        $install = Join-Path $fixtureRoot "$scenario/Studio with spaces"
        [IO.Directory]::CreateDirectory($install) | Out-Null
        Copy-Item -Path (Join-Path $fixtureRoot 'harness-output/*') -Destination $install -Recurse
        Copy-Item -LiteralPath (Join-Path $fixtureRoot 'runner-output') -Destination (Join-Path $install 'Updater') -Recurse
        Write-Utf8 (Join-Path $install 'payload.txt') 'old'
        Write-Utf8 (Join-Path $install 'obsolete.dll') 'old obsolete'
        Write-Utf8 (Join-Path $install 'personal.json') 'personal data'
        Write-Utf8 (Join-Path $install 'ziap-installed-files.json') (@{schemaVersion=1;files=@('payload.txt','obsolete.dll','ziap-installed-files.json')} | ConvertTo-Json)
        $newContent = Join-Path $fixtureRoot "$scenario/NewStudio"
        Copy-Item -LiteralPath $install -Destination $newContent -Recurse
        Remove-Item -LiteralPath (Join-Path $newContent 'obsolete.dll')
        Remove-Item -LiteralPath (Join-Path $newContent 'personal.json')
        Write-Utf8 (Join-Path $newContent 'payload.txt') $(if($scenario -eq 'failure'){'broken'}elseif($scenario -eq 'interrupted'){'wait'}else{'new'})
        Write-Utf8 (Join-Path $newContent 'ziap-update-capabilities.json') '{"protocolVersion":1}'
        $zip = Join-Path $fixtureRoot "$scenario/update.zip"
        Compress-Archive -LiteralPath $newContent -DestinationPath $zip -CompressionLevel Fastest
        $manifest = @{schemaVersion=1;appId='ziap-studio';channel='stable';version='1.2.3';build=12;publishedAt=[DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ');releaseNotes='Ephemeral integration fixture';minimumWindowsBuild=19041;minimumUpdaterVersion='1.0.0';packages=@(@{rid='win-x64';format='zip';fileName='update.zip';size=(Get-Item -LiteralPath $zip).Length;sha256=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant();archiveRoot='NewStudio'})}
        $bytes = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Depth 6))
        $signature = @{schemaVersion=1;algorithm='RSA-PSS-SHA256';keyId='smoke';manifestSha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant();signature=[Convert]::ToBase64String($rsa.SignData($bytes,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss))}
        $signed = Join-Path $fixtureRoot "$scenario/signed.json"
        Write-Utf8 $signed (@{manifestBase64=[Convert]::ToBase64String($bytes);signature=$signature} | ConvertTo-Json -Depth 6)
        $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $install 'ZiapStudio.exe'))
        $start.UseShellExecute=$false; $start.CreateNoWindow=$true; $start.WorkingDirectory=$install
        $start.ArgumentList.Add($scenario); $start.ArgumentList.Add($zip); $start.ArgumentList.Add($signed)
        $parent = [Diagnostics.Process]::Start($start)
        Wait-File (Join-Path $install 'result-ready.txt')
        $id = [IO.File]::ReadAllText((Join-Path $install 'result-ready.txt'))
        $runs.Add($id)
        if (!$parent.WaitForExit(30000)) { throw 'Il processo padre non si è chiuso.' }
        if ($parent.ExitCode -ne 0) { throw "Il processo padre è fallito: $($parent.ExitCode)" }
        $parent.Dispose()
        if ($scenario -eq 'interrupted') {
            Wait-File (Join-Path $install 'result-child-pid.txt')
            $jobRoot = Join-Path $install ".ziap-update/$id"
            $helperIdentity = [IO.File]::ReadAllText((Join-Path $jobRoot 'helper.pid')).Split('|')
            $helper = [Diagnostics.Process]::GetProcessById([int]$helperIdentity[0])
            if ($helper.StartTime.ToUniversalTime().Ticks -ne [long]$helperIdentity[1]) { throw 'Identità helper cambiata.' }
            $helper.Kill(); $helper.WaitForExit(); $helper.Dispose()
            $child = [Diagnostics.Process]::GetProcessById([int][IO.File]::ReadAllText((Join-Path $install 'result-child-pid.txt')))
            $child.Kill(); $child.WaitForExit(); $child.Dispose()
            $recoveryStart = [Diagnostics.ProcessStartInfo]::new((Join-Path $install 'ZiapStudio.exe'))
            $recoveryStart.UseShellExecute=$false; $recoveryStart.CreateNoWindow=$true; $recoveryStart.ArgumentList.Add('--recover-start')
            $recovery = [Diagnostics.Process]::Start($recoveryStart)
            if (!$recovery.WaitForExit(30000) -or $recovery.ExitCode -ne 0) { throw 'Avvio ripristino fallito.' }
            $recovery.Dispose()
        }
        $expectedResult = switch ($scenario) { 'success' {'result-success.txt'}; 'failure' {'result-restored.txt'}; 'cancel' {'result-cancelled.txt'}; 'interrupted' {'result-restored.txt'} }
        Wait-File (Join-Path $install $expectedResult)
        $expectedPayload = if($scenario -eq 'success'){'new'}else{'old'}
        if ([IO.File]::ReadAllText((Join-Path $install 'payload.txt')) -ne $expectedPayload) { throw "Payload non corretto: $scenario" }
        if ([IO.File]::ReadAllText((Join-Path $install 'personal.json')) -ne 'personal data') { throw 'File personale modificato.' }
        if ($scenario -ne 'success' -and !(Test-Path -LiteralPath (Join-Path $install 'obsolete.dll'))) { throw 'File precedente non ripristinato.' }
        if ($scenario -eq 'success' -and (Test-Path -LiteralPath (Join-Path $install 'obsolete.dll'))) { throw 'File obsoleto non rimosso.' }
        $jobRoot = Join-Path $install ".ziap-update/$id"
        $helperPid = [int]([IO.File]::ReadAllText((Join-Path $jobRoot 'helper.pid')).Split('|')[0])
        try { $helper=[Diagnostics.Process]::GetProcessById($helperPid); if(!$helper.WaitForExit(10000)){throw 'Updater ancora in esecuzione.'}; $helper.Dispose() } catch [ArgumentException] { }
        Write-Output "PASS $scenario : installazione nella stessa cartella, riavvio/ripristino/annullamento e file personali conservati."
    }
    $completed=$true
}
finally {
    $rsa.Dispose()
    if ($completed) {
        $resolved=[IO.Path]::GetFullPath($fixtureRoot)
        if(!$resolved.StartsWith([IO.Path]::GetFullPath($fixtureParent)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Percorso temporaneo non sicuro.'}
        Remove-Item -LiteralPath $resolved -Recurse -Force
        $runnerParent=[IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'Zenkaiverse/ZIAP Studio/updater-runs'))
        foreach($id in $runs){
            if(![Guid]::TryParseExact($id,'N',[ref][Guid]::Empty)){throw 'ID runner non valido.'}
            $runner=[IO.Path]::GetFullPath((Join-Path $runnerParent $id))
            if(!$runner.StartsWith($runnerParent+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Percorso runner non sicuro.'}
            if(Test-Path -LiteralPath $runner){Remove-Item -LiteralPath $runner -Recurse -Force}
        }
    } else { Write-Output "Fixture conservate per la diagnosi: $fixtureRoot" }
}
