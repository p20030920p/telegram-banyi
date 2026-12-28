#requires -Version 7.0
[CmdletBinding()]
param(
    [string] $WorkDir = (Join-Path $env:LOCALAPPDATA 'BanyiBuild\Qwen-native-b13718'),
    [ValidateSet('arm64-v8a', 'x86_64')]
    [string[]] $Abis = @('arm64-v8a', 'x86_64'),
    [ValidateRange(1,64)]
    [int] $Jobs = 6
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$cmake = (Get-Command cmake.exe).Source
$sevenZip = Join-Path $env:ProgramFiles '7-Zip\7z.exe'
$root = (New-Item $WorkDir -ItemType Directory -Force).FullName.Replace('\','/')
$outDir = Join-Path (Split-Path $PSScriptRoot) 'jniLibs'

function Expand-VerifiedDependency {
    param([string] $Name, [string] $Url, [string] $Hash, [string] $ExpectedPath)
    $archive = Join-Path $root $Name
    if (-not (Test-Path -LiteralPath $archive)) {
        & curl.exe --fail --location --retry 4 --retry-all-errors --continue-at - $Url --output "$archive.partial"
        if ($LASTEXITCODE) { throw "Download failed: $Name" }
        if ((Get-FileHash -LiteralPath "$archive.partial").Hash -ne $Hash) {
            throw "Unexpected SHA-256 for $Name. Check the upstream release before retrying."
        }
        Move-Item -LiteralPath "$archive.partial" -Destination $archive
    } elseif ((Get-FileHash -LiteralPath $archive).Hash -ne $Hash) {
        throw "Unexpected SHA-256 for $archive"
    }
    if (-not (Test-Path -LiteralPath (Join-Path $root $ExpectedPath))) {
        if (Test-Path -LiteralPath $sevenZip) {
            & $sevenZip x -y -bso0 -bsp0 $archive
        } else {
            & $cmake -E tar xf $archive
        }
        if ($LASTEXITCODE) { throw "Extraction failed: $Name" }
    }
}

Push-Location -LiteralPath $root
try {
    Expand-VerifiedDependency 'android-ndk-r28c-windows.zip' 'https://dl.google.com/android/repository/android-ndk-r28c-windows.zip' '6BEC98AC2354D8A919760889A1A41D020132E5E8CFA1B1FE51610A72C36A466B' 'android-ndk-r28c/build/cmake/android.toolchain.cmake'
    Expand-VerifiedDependency 'ninja-win.zip' 'https://github.com/ninja-build/ninja/releases/download/v1.13.2/ninja-win.zip' '07FC8261B42B20E71D1720B39068C2E14FFCEE6396B76FB7A795FB460B78DC65' 'ninja.exe'
    Expand-VerifiedDependency 'llama-b13718.zip' 'https://codeload.github.com/ggml-org/llama.cpp/zip/refs/tags/b13718' '0EC74D846519984D225789757A4AB105BE5676509313980F007FAAA25A5DA2FF' 'llama.cpp-b13718/include/llama.h'
    $ndk = "$root/android-ndk-r28c"
    $tools = "$ndk/toolchains/llvm/prebuilt/windows-x86_64/bin"
    New-Item "$root/stage" -ItemType Directory -Force | Out-Null
    foreach ($src in 'CMakeLists.txt', 'QwenEngine.cpp', 'exports.map') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $src) -Destination "$root/stage"
    }
    foreach ($abi in $Abis) {
        $argsCmake = @(
            '-S', "$root/stage", '-B', "$root/$abi", '-G', 'Ninja',
            "-DCMAKE_MAKE_PROGRAM=$root/ninja.exe",
            "-DLLAMA_DIR=$root/llama.cpp-b13718",
            "-DCMAKE_TOOLCHAIN_FILE=$ndk/build/cmake/android.toolchain.cmake",
            "-DANDROID_ABI=$abi", '-DANDROID_PLATFORM=android-26',
            '-DANDROID_STL=c++_static', '-DCMAKE_BUILD_TYPE=Release'
        )
        & $cmake @argsCmake
        if ($LASTEXITCODE) { throw "CMake configure failed: $abi" }
        & $cmake --build "$root/$abi" --target banyi --parallel $Jobs
        if ($LASTEXITCODE) { throw "Build failed: $abi" }
        $lib = "$root/$abi/libbanyi.stripped.so"
        & "$tools/llvm-strip.exe" --strip-unneeded -o $lib "$root/$abi/libbanyi.so"
        if ($LASTEXITCODE) { throw "Strip failed: $abi" }
        $elf = & "$tools/llvm-readelf.exe" --dyn-syms -l -d $lib
        if ($LASTEXITCODE) { throw "ELF inspection failed: $abi" }
        $segments = @($elf -match '^\s*LOAD\s')
        if (-not $segments.Count -or ($segments -notmatch '\s0x4000\s*$')) {
            throw "Expected 16 KiB ELF segment alignment: $abi"
        }
        foreach ($method in 'openModel', 'translate', 'cancel', 'closeModel') {
            if (-not ($elf -match "GLOBAL.*Java_com_banyi_reader_QwenEngine_$method\s*$")) {
                throw "JNI export missing: $method"
            }
        }
        foreach ($line in ($elf -match '\(NEEDED\)')) {
            if ($line -notmatch '\[lib(android|log|m|dl|c)\.so\]') { throw "Unexpected dependency: $line" }
        }
        New-Item "$outDir/$abi" -ItemType Directory -Force | Out-Null
        Copy-Item -LiteralPath $lib -Destination "$outDir/$abi/libbanyi.so"
        Get-FileHash -LiteralPath "$outDir/$abi/libbanyi.so"
    }
} finally {
    Pop-Location
}
