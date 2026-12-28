#Requires -Version 7.2
<#
.SYNOPSIS
Build a signed com.banyi.reader APK. Run with JDK 17 and py -3.12 on Windows.
.EXAMPLE
./build.ps1 -SdkRoot C:\sdk -Output C:\release\Banyi.apk -ModelPath C:\models\Qwen3-1.7B-Q4_K_M.gguf
.DESCRIPTION
SdkRoot houses the extracted Android 36 platform and build-tools archives.
Omit ModelPath for a compact APK that imports a GGUF on the phone.
Only the original Windows user can unlock this app's local signing material.
Keep %LOCALAPPDATA%\BanyiSigning and the original Windows user profile for upgrades.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SdkRoot,
    [Parameter(Mandatory)][string]$Output,
    [string[]]$ModelPath = @()
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Signing requires Windows CurrentUser DPAPI.' }

function Invoke-AndroidTool([string]$Tool, [string[]]$Arguments) {
    & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Tool failed ($LASTEXITCODE)" }
}

function Invoke-SigningTool([string]$Tool, [string[]]$Arguments, [byte[]]$Secret) {
    # Never place the password in arguments, the calling shell's environment or files.
    $exe = Get-Command $Tool -CommandType Application | Select-Object -First 1 -ExpandProperty Source
    $start = [System.Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    foreach ($name in '_JAVA_OPTIONS','JAVA_TOOL_OPTIONS','JDK_JAVA_OPTIONS') {
        [void]$start.Environment.Remove($name)
    }
    $start.Environment['BANYI_SIGN_PASS'] = [Convert]::ToHexString($Secret)
    try { $child = [System.Diagnostics.Process]::Start($start) }
    finally { [void]$start.Environment.Remove('BANYI_SIGN_PASS') }
    try {
        $child.WaitForExit()
        if ($child.ExitCode -ne 0) { throw "Signing tool failed ($($child.ExitCode))" }
    }
    finally { $child.Dispose() }
}

function New-SignedApk([string]$Jar, [string]$Work) {
    $signing = Join-Path $env:LOCALAPPDATA 'BanyiSigning'
    [void][IO.Directory]::CreateDirectory($signing)
    $store = Join-Path $signing 'com.banyi.reader.p12'
    $password = Join-Path $signing 'com.banyi.reader.dpapi'
    $scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
    $guard = [IO.File]::Open((Join-Path $signing 'com.banyi.reader.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    $secret = $null
    try {
        if ([IO.File]::Exists($store) -or [IO.File]::Exists($password)) {
            if (-not ([IO.File]::Exists($store) -and [IO.File]::Exists($password))) {
                throw 'Incomplete local signing material. Restore the original key pair before signing an upgrade.'
            }
            $secret = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($password), $null, $scope)
        }
        else {
            $secret = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
            $sealed = [Security.Cryptography.ProtectedData]::Protect($secret, $null, $scope)
            $candidate = Join-Path $signing ([guid]::NewGuid().ToString('N') + '.p12')
            try {
                Invoke-SigningTool 'keytool.exe' @(
                    '-genkeypair','-noprompt','-alias','banyi','-dname','CN=Banyi Android',
                    '-keyalg','RSA','-keysize','3072','-validity','12000','-storetype','PKCS12',
                    '-keystore',$candidate,'-storepass:env','BANYI_SIGN_PASS','-keypass:env','BANYI_SIGN_PASS'
                ) $secret
                [IO.File]::WriteAllBytes($password, $sealed)
                [IO.File]::Move($candidate, $store)
            }
            finally { if ([IO.File]::Exists($candidate)) { Remove-Item -LiteralPath $candidate -Force } }
        }
        Invoke-SigningTool 'java.exe' @(
            '-Xmx1g','-jar',$Jar,'sign','--ks',$store,'--ks-type','PKCS12','--ks-key-alias','banyi',
            '--ks-pass','env:BANYI_SIGN_PASS','--key-pass','env:BANYI_SIGN_PASS',
            '--v1-signing-enabled','false','--v2-signing-enabled','true',
            '--v3-signing-enabled','true','--v4-signing-enabled','false',
            '--alignment-preserved','true',
            '--out',"$Work\signed.apk","$Work\aligned.apk"
        ) $secret
    }
    finally {
        if ($null -ne $secret) { [Array]::Clear($secret, 0, $secret.Length) }
        $guard.Dispose()
    }
}

$SdkRoot = (Resolve-Path -LiteralPath $SdkRoot).ProviderPath
$platform = Join-Path $SdkRoot 'android-36\android.jar'
$tools = Join-Path $SdkRoot 'android-16'
if (-not (Test-Path -LiteralPath $platform)) { $platform = Join-Path $SdkRoot 'platforms\android-36\android.jar' }
if (-not (Test-Path -LiteralPath "$tools\aapt2.exe")) { $tools = Join-Path $SdkRoot 'build-tools\36.0.0' }
$signer = Join-Path $tools 'lib\apksigner.jar'
$d8 = Join-Path $tools 'lib\d8.jar'
foreach ($file in $platform,$signer,$d8,"$tools\aapt2.exe","$tools\zipalign.exe") {
    if (-not [IO.File]::Exists($file)) { throw "Missing Android SDK component: $file" }
}
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetExtension($Output) -ne '.apk') { throw 'Output must be an .apk path.' }
$build = [IO.Directory]::CreateDirectory((Join-Path $env:LOCALAPPDATA 'BanyiBuild')).FullName
$name = 'apk-' + [guid]::NewGuid().ToString('N')
$work = Join-Path $build $name
[void][IO.Directory]::CreateDirectory($work)
try {
    foreach ($sub in 'res\drawable-nodpi','gen','classes','dex') {
        [void][IO.Directory]::CreateDirectory((Join-Path $work $sub))
    }
    Copy-Item -LiteralPath "$PSScriptRoot\..\源码\app\Assets\mark.png" -Destination "$work\res\drawable-nodpi\mark.png"
    Copy-Item -LiteralPath "$PSScriptRoot\AndroidManifest.xml" -Destination "$work\AndroidManifest.xml"
    Invoke-AndroidTool "$tools\aapt2.exe" @('compile','--dir',"$work\res",'-o',"$work\resources.zip")
    Invoke-AndroidTool "$tools\aapt2.exe" @(
        'link','-I',$platform,'--manifest',"$work\AndroidManifest.xml",'--java',"$work\gen",
        '-o',"$work\base.apk","$work\resources.zip"
    )
    $sources = Get-ChildItem -LiteralPath "$PSScriptRoot\src","$work\gen" -Filter '*.java' -File -Recurse |
        Sort-Object FullName | Select-Object -ExpandProperty FullName
    Invoke-AndroidTool 'javac.exe' (@(
        '-source','8','-target','8','-encoding','UTF-8','-proc:none','-g:none',
        '-bootclasspath',"$platform;$tools\core-lambda-stubs.jar",'-classpath',"$work\classes",'-d',"$work\classes"
    ) + $sources)
    Invoke-AndroidTool 'jar.exe' @('--create','--file',"$work\classes.jar",'--no-manifest','-C',"$work\classes",'.')
    Invoke-AndroidTool 'java.exe' @(
        '-Xmx1g','-cp',$d8,'com.android.tools.r8.D8','--release','--min-api','26',
        '--lib',$platform,'--output',"$work\dex","$work\classes.jar"
    )
    $pack = @('-3.12','-I',"$PSScriptRoot\pack.py",$work)
    foreach ($path in $ModelPath) { $pack += @('--model',(Resolve-Path -LiteralPath $path).ProviderPath) }
    Invoke-AndroidTool 'py.exe' $pack
    # -P applies to native libraries. Use the same alignment for the stored GGUF.
    Invoke-AndroidTool "$tools\zipalign.exe" @('-P','16','16384',"$work\unsigned.apk","$work\aligned.apk")
    New-SignedApk $signer $work
    Invoke-AndroidTool 'java.exe' @('-Xmx1g','-jar',$signer,'verify','--verbose','--print-certs',"$work\signed.apk")
    Invoke-AndroidTool "$tools\zipalign.exe" @('-c','-P','16','16384',"$work\signed.apk")
    Invoke-AndroidTool 'py.exe' ($pack + '--verify')
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output))
    Copy-Item -LiteralPath "$work\signed.apk" -Destination $Output -Force
    Get-FileHash -LiteralPath $Output -Algorithm SHA256
}
finally {
    $target = (Resolve-Path -LiteralPath $work).ProviderPath
    $base = (Resolve-Path -LiteralPath $build).ProviderPath
    if ([IO.Path]::GetDirectoryName($target) -eq $base -and [IO.Path]::GetFileName($target) -ceq $name -and
        $name -cmatch '^apk-[0-9a-f]{32}$' -and -not ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
