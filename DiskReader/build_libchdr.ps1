$ErrorActionPreference = "Stop"

Write-Output "Building libchdr dependency for current system"

$srcDir = Join-Path $PSScriptRoot "libchdr"
$buildDir = Join-Path $srcDir "build"

if (-not (Test-Path -Path (Join-Path $srcDir "CMakeLists.txt"))) {
    Write-Error "libchdr submodule not found at '$srcDir'. Run 'git submodule update --init --recursive'."
    exit 1
}

# Find the installation path of Visual Studio
$vswherePath = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path -Path $vswherePath)) {
    Write-Error "vswhere.exe not found at '$vswherePath'. Install Visual Studio with C++ build tools."
    exit 1
}

$vsPath = & $vswherePath -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath

if (-not $vsPath) {
    Write-Error "Visual Studio with C++ build tools not found."
    exit 1
}

# Path to the Dev Shell module
$devShellPath = Join-Path $vsPath "Common7\Tools\Microsoft.VisualStudio.DevShell.dll"

# Import and initialize the environment (targeting x64)
Import-Module $devShellPath
Enter-VsDevShell -VsInstallPath $vsPath -SkipAutomaticLocation -Arch amd64

if (-not (Test-Path -Path $buildDir)) {
    New-Item -Path $buildDir -ItemType Directory -Force | Out-Null
}

if (-not (Test-Path -Path (Join-Path $buildDir "build.ninja"))) {
    cmake -S $srcDir -B $buildDir -DCMAKE_BUILD_TYPE=Release -G Ninja
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

cmake --build $buildDir
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
