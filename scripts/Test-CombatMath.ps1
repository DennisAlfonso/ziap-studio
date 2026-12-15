param([string]$FusionRoot = 'D:\Zenkaiverse\Fusion-Hexella-Dive')
$ErrorActionPreference = 'Stop'
$studioRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runRoot = Join-Path $studioRoot ('.codex-temp\combat-math-' + [Guid]::NewGuid().ToString('N'))
$projectRoot = Join-Path $runRoot 'project'
New-Item -ItemType Directory -Force $projectRoot | Out-Null
Copy-Item -LiteralPath (Join-Path $FusionRoot 'data'), (Join-Path $FusionRoot 'locales') -Destination $projectRoot -Recurse
$pluginRoot = Join-Path $projectRoot 'js\plugins\zenkaiDevPlugins'
New-Item -ItemType Directory -Force $pluginRoot | Out-Null
Copy-Item -LiteralPath (Join-Path $FusionRoot 'js\plugins.js') -Destination (Join-Path $projectRoot 'js')
Copy-Item -LiteralPath (Join-Path $FusionRoot 'js\plugins\zenkaiDevPlugins\FHD_ClassData.js') -Destination $pluginRoot
Copy-Item -LiteralPath (Join-Path $studioRoot 'tests\class-math.checks.js') -Destination $runRoot
$appRoot = Join-Path $runRoot 'app'
dotnet build (Join-Path $studioRoot 'src\ZiapStudio') -p:ZiapUiSmokeTest=true -p:WindowsPackageType=None -p:Platform=x64 -o ($appRoot + '\')
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
$oldProject = $env:ZIAP_COMBAT_MATH_PROJECT
try {
    $env:ZIAP_COMBAT_MATH_PROJECT = $projectRoot
    $testProcess = Start-Process -FilePath (Join-Path $appRoot 'ZiapStudio.exe') -ArgumentList '--combat-math-smoke' -WindowStyle Hidden -PassThru
    $deadline = [DateTime]::UtcNow.AddMinutes(2)
    while (!(Test-Path -LiteralPath (Join-Path $runRoot 'native-report.json'))) {
        if (Test-Path -LiteralPath (Join-Path $runRoot 'failure.txt')) { throw (Get-Content -LiteralPath (Join-Path $runRoot 'failure.txt') -Raw) }
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Native smoke timeout' }
        Start-Sleep -Milliseconds 250
    }
    Get-Content -LiteralPath (Join-Path $runRoot 'native-report.json')
    Write-Output "Screenshots and reports: $runRoot"
} finally {
    $env:ZIAP_COMBAT_MATH_PROJECT = $oldProject
    if ($testProcess -and !$testProcess.HasExited) { Stop-Process -Id $testProcess.Id }
}
