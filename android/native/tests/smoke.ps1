#requires -Version 7.0
param(
    [string] $ModelPath,
    [ValidateSet(0,1,2)] [int] $Variant = 0,
    [string] $WorkDir = (Join-Path $env:LOCALAPPDATA 'BanyiBuild\Qwen-native-b13718'),
    [string] $RuntimeDir = (Join-Path $PSScriptRoot '..\..\..\runtime\engine')
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path -LiteralPath $WorkDir).Path
$runtime = (Resolve-Path -LiteralPath $RuntimeDir).Path
$llama = "$root/llama.cpp-b13718"
$jdk = Split-Path (Split-Path (Get-Command javac.exe).Source)
$javaArgs = @('-Djava.library.path=.', '-Dfile.encoding=UTF-8', '-Dsun.stdout.encoding=UTF-8', '-Xcheck:jni', 'com.banyi.reader.QwenEngine')
if ($ModelPath) {
    $javaArgs += (Resolve-Path -LiteralPath $ModelPath).Path
    $javaArgs += $Variant
}

# Separate from the Android build. Only the matching Windows CPU runtime is used.
$testDir = New-Item -ItemType Directory -Force "$root/jvm-test"
Push-Location -LiteralPath $testDir
try {
    foreach ($dll in 'llama.dll', 'libomp.dll', 'ggml.dll', 'ggml-base.dll', 'ggml-cpu-*.dll') {
        Copy-Item -Path (Join-Path $runtime $dll) -Destination .
    }
    Copy-Item -LiteralPath "$PSScriptRoot/../QwenEngine.cpp" -Destination .
    Copy-Item -LiteralPath "$PSScriptRoot/QwenEngine.java.in" -Destination 'QwenEngine.java'
    $compileArgs = @(
        '-std=c++17', '-O2', '-shared', '-static-libstdc++', '-static-libgcc',
        '-Wall', '-Wextra', '-Werror', '-finput-charset=UTF-8', '-fexec-charset=UTF-8',
        "-I$jdk/include", "-I$jdk/include/win32", "-I$llama/include", "-I$llama/ggml/include",
        '-o', 'banyi.dll', 'QwenEngine.cpp', 'llama.dll', 'ggml-base.dll', 'ggml.dll'
    )
    & g++.exe @compileArgs
    if ($LASTEXITCODE) { throw 'Windows JNI build failed' }
    & javac.exe -encoding UTF-8 -d . QwenEngine.java
    if ($LASTEXITCODE) { throw 'Java test build failed' }
    & java.exe @javaArgs
    if ($LASTEXITCODE) { throw 'JNI smoke test failed' }
} finally {
    Pop-Location
}
