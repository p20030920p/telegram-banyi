# Windows PowerShell 7, .NET 10 SDK and x86_64 MinGW g++.
[CmdletBinding()]
param([switch]$Verify, [switch]$OfflineTest, [string]$DotNet)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$work=Join-Path $root '.build'
$output=Join-Path $work 'publish'
$engineDir=Join-Path $root 'runtime\engine'
$exe=Join-Path $root '伴译.exe'
if (!$DotNet) {
    $local=Join-Path $work 'dotnet\dotnet.exe'
    if (Test-Path -LiteralPath $local) { $DotNet=$local } else { $DotNet=(Get-Command dotnet.exe).Source }
}
if (!(& $DotNet --list-sdks | Where-Object {$_ -match '^10\.'})) {throw 'Rebuilding needs a .NET 10 SDK.'}
if (!(Get-Command g++.exe -ErrorAction SilentlyContinue)) {throw 'Rebuilding needs MinGW x64 g++.'}
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_HOME=Join-Path $work 'cli'
$env:NUGET_PACKAGES=Join-Path $work 'packages'
$env:DOTNET_ROOT=Split-Path -Parent $DotNet
New-Item -ItemType Directory -Force -Path $work,$output | Out-Null
Push-Location -LiteralPath $PSScriptRoot
try {
    & g++.exe -O3 -std=c++17 -finput-charset=UTF-8 -fexec-charset=UTF-8 -static -static-libgcc -static-libstdc++ -s -Wall -Iengine/include engine/worker.cpp ../runtime/engine/llama.dll ../runtime/engine/ggml.dll ../runtime/engine/ggml-base.dll -o ../.build/Banyi.Worker.exe
    if ($LASTEXITCODE) {throw 'Building local engine failed.'}
    & $DotNet restore app\Banyi.csproj --locked-mode --source https://api.nuget.org/v3/index.json --nologo
    if ($LASTEXITCODE) {throw 'NuGet restore failed. Check the SDK version and package source.'}
    & $DotNet publish app\Banyi.csproj -c Release -r win-x64 -o $output --no-restore --nologo
    if ($LASTEXITCODE) {throw 'Publishing failed.'}
    Copy-Item -LiteralPath (Join-Path $work 'Banyi.Worker.exe') -Destination $engineDir -Force
    Copy-Item -LiteralPath (Join-Path $output 'Banyi.exe') -Destination $exe -Force
} finally { Pop-Location }
if ($Verify -or $OfflineTest) {
    $argsToRun=if($OfflineTest){'--self-test --local-only'}else{'--self-test'}
    $run=Start-Process -FilePath $exe -ArgumentList $argsToRun -WorkingDirectory $root -WindowStyle Hidden -PassThru -Wait
    Get-Content -LiteralPath (Join-Path $work 'check\results.txt')
    if ($run.ExitCode) { throw "Checks failed ($($run.ExitCode))" }
}
Write-Output "Ready $exe"
