#Requires -Version 7.2
[CmdletBinding()]
param([string]$Wix, [string]$UIExtension)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$build = Join-Path $root '.build\installer'
$output = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $build,$output -Force | Out-Null
$lock = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'runtime.lock.json') | ConvertFrom-Json
$project = [xml](Get-Content -LiteralPath (Join-Path $root '源码\app\Banyi.csproj') -Raw)
$version = $project.Project.PropertyGroup.Version
$setup = Join-Path $output "Banyi-$version-win-x64.msi"
$exe = (Get-Item -LiteralPath (Join-Path $root '伴译.exe')).VersionInfo
if ($exe.FileVersion -ne "$version.0" -or $version -notmatch '^\d+\.\d+\.\d+$') { throw 'Build the app before packaging.' }

$env:DOTNET_ROLL_FORWARD='Major'
if (!$Wix) {
    $toolPath=Join-Path $build 'tools'
    $Wix=Join-Path $toolPath 'wix.exe'
    if (!(Test-Path -LiteralPath $Wix)) {
        & dotnet.exe tool install wix --tool-path $toolPath --version 4.0.6 --add-source https://api.nuget.org/v3/index.json
        if ($LASTEXITCODE) {throw 'Unable to install WiX in the local build directory.'}
    }
}
if (!$UIExtension) {
    Push-Location -LiteralPath $build
    try {
        $UIExtension=Join-Path $build '.wix\extensions\WixToolset.UI.wixext\4.0.6\wixext4\WixToolset.UI.wixext.dll'
        if (!(Test-Path -LiteralPath $UIExtension)) {
            & $Wix extension add WixToolset.UI.wixext/4.0.6
            if ($LASTEXITCODE) {throw 'Unable to load the WiX setup UI.'}
        }
    } finally {Pop-Location}
}

# Include only the enumerated app files and hashed dependencies, never a profile or arbitrary output.
$parts = [Collections.Generic.List[string]]::new()
$inventory = [Collections.Generic.List[object]]::new()
function Add-BanyiPayload([string]$Relative, [string]$Directory, [string]$Hash='', [int]$Disk=1) {
    $fullname = Join-Path $root $Relative
    $file = Get-Item -LiteralPath $fullname
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected file for $Relative" }
    $actual = (Get-FileHash -LiteralPath $fullname -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($Hash -and $Hash -ne $actual) { throw "Unexpected SHA-256 for $Relative" }
    $item = if ($Directory -eq 'INSTALLFOLDER') { $file.Name } else { $Relative }
    $identity = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes('Banyi-MSI-1/'+$item))
    $guid = [guid]::new([byte[]]$identity[0..15])
    $id = 'b'+$guid.ToString('N')
    $escaped = [Security.SecurityElement]::Escape($fullname)
    $parts.Add((('<Component Id="C_{0}" Directory="{1}" Guid="{2}">' +
      '<File Id="F_{0}" Source="{3}" DiskId="{4}" />' +
      '<RegistryValue Root="HKCU" Key="Software\Banyi\Installer\Files" Name="{0}" Value="[ProductVersion]" Type="string" KeyPath="yes" />' +
      '</Component>') -f $id,$Directory,$guid,$escaped,$Disk))
    $inventory.Add([ordered]@{path=$item; size=$file.Length; sha256=$actual})
}
Add-BanyiPayload '伴译.exe' INSTALLFOLDER
Add-BanyiPayload 'docs\使用说明.txt' INSTALLFOLDER
foreach ($name in @('dotnet-LICENSE.txt','dotnet-THIRD-PARTY.txt','WebView2-LICENSE.txt','WebView2-NOTICE.txt','WindowsDesktop-LICENSE.txt')) {
    Add-BanyiPayload "runtime\$name" RuntimeFolder
}
foreach ($name in @('Banyi.Worker.exe','LICENSE-llama.cpp','LICENSE-LLVM-OpenMP')) {
    Add-BanyiPayload "runtime\engine\$name" EngineFolder
}
foreach ($entry in $lock.llama.files) {
    Add-BanyiPayload ('runtime\engine\'+$entry.name) EngineFolder $entry.sha256
}
foreach ($name in @('License.txt','Notice.txt','Model.md')) {
    Add-BanyiPayload "runtime\models\$name" ModelFolder
}
Add-BanyiPayload ('runtime\models\'+$lock.model.name) ModelFolder $lock.model.sha256 2
$manifest = Join-Path $build 'files.json'
$inventory | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
$payload = Join-Path $build 'Payload.wxs'
'<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment><ComponentGroup Id="BanyiPayload">' +
    ($parts -join [Environment]::NewLine) + '</ComponentGroup></Fragment></Wix>' |
    Set-Content -LiteralPath $payload -Encoding utf8NoBOM

& (Join-Path $PSScriptRoot 'Setup-Resources.ps1') -WorkRoot $root -BuildRoot $build -Version $version
Write-Host "Building $setup with $($inventory.Count) files"
& $Wix build -arch x64 -culture zh-CN -ext $UIExtension -d "AppVersion=$version" -d "WorkRoot=$root" -d "BuildRoot=$build" -intermediateFolder (Join-Path $build 'intermediate') -cc (Join-Path $build 'cabs') -pdbtype none -o $setup (Join-Path $PSScriptRoot 'Banyi.wxs') $payload
if ($LASTEXITCODE) {throw "WiX failed with exit code $LASTEXITCODE"}
$hash = (Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant()
"$hash  $([IO.Path]::GetFileName($setup))" | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
Write-Host "Installer   $setup"
Write-Host "SHA-256     $hash"
