#Requires -Version 7.2
[CmdletBinding()]
param([string]$LlamaArchive, [string]$LocalModel, [switch]$WithQwen, [string]$QwenModel)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$lock = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'runtime.lock.json') -Raw | ConvertFrom-Json
$cache = Join-Path $root '.build\downloads'
$engine = Join-Path $root 'runtime\engine'
$models = Join-Path $root 'runtime\models'
New-Item -ItemType Directory -Force -Path $cache,$engine,$models | Out-Null

function Test-BanyiFile([string]$File, [string]$Expected) {
    (Test-Path -LiteralPath $File -PathType Leaf) -and ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -eq $Expected)
}
function Get-BanyiDependency([string]$File, [string]$Existing, $Spec) {
    if (Test-BanyiFile $File $Spec.sha256) { return $File }
    if ($Existing) {
        $path = (Resolve-Path -LiteralPath $Existing).Path
        if (!(Test-BanyiFile $path $Spec.sha256)) { throw "Unexpected SHA-256 for $path" }
        return $path
    }
    $temp = $File + '.partial'
    Write-Host "Fetching $([IO.Path]::GetFileName($File)) from $(([uri]$Spec.url).Host)"
    & curl.exe --fail --location --silent --show-error --proto '=https' --proto-redir '=https' --connect-timeout 25 --retry 3 --output $temp $Spec.url
    if ($LASTEXITCODE -or !(Test-BanyiFile $temp $Spec.sha256)) { throw "Download or hash verification failed for $File" }
    [IO.File]::Move($temp,$File,$true)
    return $File
}

$missing = @($lock.llama.files | Where-Object { !(Test-BanyiFile (Join-Path $engine $_.name) $_.sha256) })
if ($missing.Count) {
    $zip = Get-BanyiDependency (Join-Path $cache 'llama-b13718-vulkan-x64.zip') $LlamaArchive $lock.llama
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($file in $missing) {
            if ($file.name -notmatch '^[a-zA-Z0-9_.-]+\.dll$') { throw 'Invalid engine file name.' }
            $entry = $archive.GetEntry($file.name)
            if (!$entry) { throw "Missing from engine archive: $($file.name)" }
            $out = Join-Path $engine $file.name
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$out+'.partial',$true)
            if (!(Test-BanyiFile ($out+'.partial') $file.sha256)) { throw "Unexpected DLL hash for $out" }
            [IO.File]::Move($out+'.partial',$out,$true)
        }
    } finally { $archive.Dispose() }
}
$target = Join-Path $models $lock.model.name
$source = Get-BanyiDependency $target $LocalModel $lock.model
if ($source -ne $target) {
    Copy-Item -LiteralPath $source -Destination ($target+'.partial') -Force
    if (!(Test-BanyiFile ($target+'.partial') $lock.model.sha256)) { throw 'Model copy did not verify.' }
    [IO.File]::Move($target+'.partial',$target,$true)
}
Write-Host "Verified $($lock.llama.files.Count) native libraries and HY-MT1.5 Q6_K."
if ($WithQwen -or $QwenModel) {
    $target = Join-Path $models $lock.qwen.name
    $source = Get-BanyiDependency $target $QwenModel $lock.qwen
    if ($source -ne $target) {
        Copy-Item -LiteralPath $source -Destination ($target+'.partial') -Force
        if (!(Test-BanyiFile ($target+'.partial') $lock.qwen.sha256)) { throw 'Qwen copy did not verify.' }
        [IO.File]::Move($target+'.partial',$target,$true)
    }
    Write-Host 'Verified Qwen3 4B Instruct 2507 Q4_K_M.'
}
