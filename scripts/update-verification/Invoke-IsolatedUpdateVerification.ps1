param([switch]$NativeAot)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'This verification uses Windows app hosts and named pipes.' }

$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$testRoot = Join-Path $repository ('tmp\update-verification\' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $testRoot 'source'
$updaterSource = Join-Path $source 'TaskbarLyrics.Updater'
$installerSource = Join-Path $source 'TaskbarLyrics.Installer\Core'
$harnessSource = Join-Path $source 'Harness'
foreach ($directory in @($updaterSource, $installerSource, $harnessSource)) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
}

Get-ChildItem -LiteralPath (Join-Path $repository 'TaskbarLyrics.Updater') -File |
    Where-Object { $_.Extension -in '.cs', '.csproj', '.tsv' } |
    Copy-Item -Destination $updaterSource
Copy-Item -LiteralPath (Join-Path $repository 'TaskbarLyrics.Installer\Core\InstallManifest.cs') -Destination $installerSource
Get-ChildItem -LiteralPath $PSScriptRoot -File |
    Where-Object { $_.Extension -in '.cs', '.csproj' } |
    Copy-Item -Destination $harnessSource

Copy-Item -LiteralPath (Join-Path $repository 'TaskbarLyrics.App\UpdateStartup.cs') -Destination $harnessSource
$updater = Join-Path $updaterSource 'TaskbarLyrics.Updater.csproj'
$harness = Join-Path $harnessSource 'Harness.csproj'

function Invoke-VerificationBuild {
    param([string]$LogName, [string[]]$Arguments)
    $log = Join-Path $testRoot $LogName
    & dotnet @Arguments *> $log
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $log -Tail 22
        throw "Build failed. See $log"
    }
}

$buildOptions = @('-c', 'Release', '-m:1', '-p:UseSharedCompilation=false', '-p:NuGetAudit=false', '-p:DefineConstants=UPDATE_TEST_HOST')
$updaterOutput = Join-Path $testRoot 'updater'
$oldHost = Join-Path $testRoot 'old'
$newHost = Join-Path $testRoot 'new'
$driver = Join-Path $testRoot 'driver'

Write-Output "Isolated update verification artifacts at $testRoot"
$publishing = if ($NativeAot) { @('-p:PublishAot=true', '-p:TreatWarningsAsErrors=true') }
              else { @('--self-contained', 'false', '-p:PublishSingleFile=true') }
Invoke-VerificationBuild 'build-updater.log' (@('publish', $updater, '-r', 'win-x64', '-o', $updaterOutput) + $publishing + $buildOptions)
Invoke-VerificationBuild 'build-old.log' (@('build', $harness, '-p:StartupObject=FixtureApp', '-p:Version=1.7.6', '-o', $oldHost) + $buildOptions)
Invoke-VerificationBuild 'build-new.log' (@('build', $harness, '-p:StartupObject=FixtureApp', '-p:Version=1.7.9', '-o', $newHost) + $buildOptions)
Invoke-VerificationBuild 'build-driver.log' (@('build', $harness, '-p:StartupObject=Verification', '-o', $driver) + $buildOptions)

& (Join-Path $driver 'TaskbarLyrics.exe') $testRoot 2>&1 | Tee-Object -FilePath (Join-Path $testRoot 'verification.log')
if ($LASTEXITCODE -ne 0) { throw "Update verification failed. See $testRoot" }
