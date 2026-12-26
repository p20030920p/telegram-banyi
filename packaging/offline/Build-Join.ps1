# Compiles the offline Windows x64 joiner. No network or account access.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Icon,
    [string]$OutputDirectory=$PSScriptRoot,
    [string]$Compiler=(Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe')
)
$ErrorActionPreference='Stop'
$source=Join-Path $PSScriptRoot 'Join.cs'
$iconPath=(Resolve-Path -LiteralPath $Icon).Path
if (!(Test-Path -LiteralPath $Compiler -PathType Leaf)) {throw 'Install the .NET Framework 4.8 C# compiler on 64-bit Windows.'}
if (!(Test-Path -LiteralPath $source -PathType Leaf)) {throw 'Missing Join.cs next to Build-Join.ps1.'}
if (!(Test-Path -LiteralPath $OutputDirectory -PathType Container)) {
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
}
$directory=(Resolve-Path -LiteralPath $OutputDirectory).Path
$exe=Join-Path $directory 'Banyi-1.1.0-Join.exe'
& $Compiler /nologo /warn:4 /target:winexe /platform:x64 /optimize+ /codepage:65001 "/win32icon:$iconPath" "/out:$exe" /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll $source
if ($LASTEXITCODE -ne 0) {throw "C# compilation failed with exit code $LASTEXITCODE."}
Get-FileHash -LiteralPath $exe -Algorithm SHA256
