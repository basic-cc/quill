# Builds the File Explorer preview handler (src/Quill.Shell) for x64 and ARM64.
# Needs Visual Studio 2022 (or Build Tools) with "Desktop development with C++" and the ARM64 build tools, plus CMake
# (bundled with Visual Studio). Output: src/Quill.Shell/out/QuillShell-x64.dll and QuillShell-arm64.dll, which
# `dotnet build` / `dotnet publish` of Quill.App copy next to Quill.exe. Without them Quill still builds and runs,
# Explorer just shows the plain file icon.
param([string[]]$Arch = @('x64', 'ARM64'), [string]$Config = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'src/Quill.Shell'
$out = Join-Path $src 'out'
New-Item -ItemType Directory $out -Force | Out-Null
foreach ($a in $Arch) {
    $name = $a.ToLowerInvariant()
    $build = Join-Path $root "build/shell-$name"
    cmake -S $src -B $build -A $a "-DQUILL_SHELL_ARCH=$name"
    if ($LASTEXITCODE -ne 0) { throw "cmake configure failed for $a" }
    cmake --build $build --config $Config
    if ($LASTEXITCODE -ne 0) { throw "cmake build failed for $a" }
    Copy-Item (Join-Path $build "$Config/QuillShell-$name.dll") $out -Force
}
Get-ChildItem $out | Format-Table Name, Length
