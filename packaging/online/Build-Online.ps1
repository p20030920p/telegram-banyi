#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$Model,
    [Parameter(Mandatory)][string]$Icon,
    [string]$Python='python.exe'
)
$ErrorActionPreference = 'Stop'
$installerPath = (Resolve-Path -LiteralPath $Installer).Path
$modelPath = (Resolve-Path -LiteralPath $Model).Path
$iconPath = (Resolve-Path -LiteralPath $Icon).Path
$csc=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc -PathType Leaf)) {throw 'Windows x64 with the .NET Framework 4.8 C# compiler is required.'}
Push-Location -LiteralPath $PSScriptRoot
try {
    & $Python -I -B -X utf8 .\make_patch.py $installerPath $modelPath .\package.gz
    if($LASTEXITCODE){throw 'The pinned source data did not validate.'}
    $binaryName='Banyi-1.1.0-win-x64-online.exe'
    & $csc /nologo /warn:4 /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32icon:$iconPath /resource:package.gz,InstallerData /out:$binaryName /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Bootstrap.cs Window.cs
    if ($LASTEXITCODE) { throw 'Bootstrapper compilation failed.' }
    $binary = Join-Path $PSScriptRoot $binaryName
    $process=Start-Process -FilePath $binary -WorkingDirectory $PSScriptRoot -ArgumentList ('--self-test "'+$modelPath+'"') -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Offline validation failed with code $($process.ExitCode)" }
    Get-FileHash -LiteralPath $binary -Algorithm SHA256
} finally { Pop-Location }
