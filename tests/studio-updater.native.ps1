#requires -Version 7.6
[CmdletBinding()]
param([string] $ArtifactsDirectory = (Join-Path $PSScriptRoot '../artifacts/updater-validated'))
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifacts=[IO.Path]::GetFullPath($ArtifactsDirectory)
$manifestPath=Join-Path $artifacts 'storage/ziap_main_storage/ziap-studio-builds/manifest.json'
$manifest=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$published=Join-Path $artifacts "release-content/ZIAP-Studio-$($manifest.version)-win-x64"
$fixture=Join-Path $repoRoot ('.codex-temp/native-update-check/'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixture) | Out-Null
$install=Join-Path $fixture 'Studio'
Copy-Item -LiteralPath $published -Destination $install -Recurse
$engine=[Security.SecurityElement]::Escape((Join-Path $published 'ZiapStudio.UpdateEngine.dll'))
$source=[Security.SecurityElement]::Escape((Join-Path $PSScriptRoot 'UpdaterHarness/NativeCoordinator.cs'))
$project="<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include=`"$source`"/><Reference Include=`"ZiapStudio.UpdateEngine`"><HintPath>$engine</HintPath></Reference></ItemGroup></Project>"
[IO.File]::WriteAllText((Join-Path $fixture 'Coordinator.csproj'),$project)
& dotnet build (Join-Path $fixture 'Coordinator.csproj') -c Release --verbosity quiet
if($LASTEXITCODE -ne 0){throw 'Build coordinatore fallita.'}
[IO.File]::WriteAllText((Join-Path $install 'personal-native-check.txt'),'preserve')
[IO.File]::WriteAllText((Join-Path $install 'obsolete-native-check.dll'),'obsolete')
$inventoryPath=Join-Path $install 'ziap-installed-files.json'
$inventory=Get-Content -LiteralPath $inventoryPath -Raw | ConvertFrom-Json
$inventory.files=@($inventory.files)+'obsolete-native-check.dll'
[IO.File]::WriteAllText($inventoryPath,($inventory|ConvertTo-Json -Depth 3))
$idPath=Join-Path $fixture 'job-id.txt'
$start=[Diagnostics.ProcessStartInfo]::new((Join-Path $fixture 'bin/Release/net8.0/Coordinator.exe'))
$start.UseShellExecute=$false; $start.CreateNoWindow=$true
$start.ArgumentList.Add((Join-Path $install 'ZiapStudio.exe')); $start.ArgumentList.Add($manifestPath); $start.ArgumentList.Add($idPath)
$parent=[Diagnostics.Process]::Start($start)
$deadline=[DateTime]::UtcNow.AddMinutes(4)
try {
    while(!$parent.HasExited){if([DateTime]::UtcNow -gt $deadline){throw 'Timeout preparazione nativa.'}; Start-Sleep -Milliseconds 200}
    if($parent.ExitCode -ne 0){throw ([IO.File]::ReadAllText($idPath+'.error'))}
    $id=[IO.File]::ReadAllText($idPath)
    $journal=Join-Path $install ".ziap-update/$id/journal.json"
    do {
        if([DateTime]::UtcNow -gt $deadline){throw 'Timeout avvio WinUI.'}
        Start-Sleep -Milliseconds 200
        $state=if(Test-Path -LiteralPath $journal){Get-Content -LiteralPath $journal -Raw|ConvertFrom-Json}else{$null}
        if($null -ne $state -and $state.phase -in @('RolledBack','RecoveryFailed')){throw "Avvio WinUI fallito: $($state.error)"}
    } while($null -eq $state -or $state.phase -ne 'Complete')
    if((Get-Content -LiteralPath (Join-Path $install 'personal-native-check.txt') -Raw) -ne 'preserve'){throw 'File personale alterato.'}
    if(Test-Path -LiteralPath (Join-Path $install 'obsolete-native-check.dll')){throw 'File obsoleto non rimosso.'}
    Write-Output "PASS WinUI $($manifest.version) build $($manifest.build): firma reale, installazione, riavvio nativo e conferma Complete."
    Write-Output "Registro: $journal"
} finally {
    $parent.Dispose()
    # Close only the application created in this uniquely named test fixture.
    foreach($process in [Diagnostics.Process]::GetProcessesByName('ZiapStudio')){
        try{
            if($process.MainModule.FileName -eq (Join-Path $install 'ZiapStudio.exe')){
                [void]$process.CloseMainWindow()
                if(!$process.WaitForExit(5000)){$process.Kill(); $process.WaitForExit()}
            }
        } finally {$process.Dispose()}
    }
}
