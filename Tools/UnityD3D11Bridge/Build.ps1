[CmdletBinding()]
param([string]$Compiler)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Compiler) {
    $cachedCompiler = Join-Path $project 'Library/NativeToolchain/llvm-mingw-20261117-ucrt-x86_64/bin/clang++.exe'
    $Compiler = if (Test-Path -LiteralPath $cachedCompiler) { $cachedCompiler } else { 'clang++' }
}
$destination = New-Item -ItemType Directory -Path (Join-Path $project 'Assets/Plugins/x86_64') -Force
$sourceFile = Join-Path $PSScriptRoot 'CodeWalkerD3D11.cpp'
$outputFile = Join-Path $destination.FullName 'CodeWalkerD3D11.dll'
# Use the x64 LLVM-MinGW toolchain (clang++ is its x86_64 driver).
& $Compiler -shared -std=c++14 -O2 -fno-exceptions -fno-rtti -static-libgcc -static-libstdc++ -o $outputFile $sourceFile -ldxguid
if ($LASTEXITCODE -ne 0) { throw "Failed to compile $sourceFile." }
