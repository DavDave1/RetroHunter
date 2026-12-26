#!/usr/bin/env bash
set -euo pipefail

echo "Building libchdr dependency for current system"

scriptDir="$(cd "$(dirname "$0")" && pwd)"
srcDir="$scriptDir/libchdr"
buildDir="$srcDir/build"

if [ ! -f "$srcDir/CMakeLists.txt" ]; then
    echo "Error: libchdr submodule not found at '$srcDir'. Run 'git submodule update --init --recursive'." >&2
    exit 1
fi

mkdir -p "$buildDir"

if [ ! -f "$buildDir/build.ninja" ]; then
    cmake -S "$srcDir" -B "$buildDir" -DCMAKE_BUILD_TYPE=Release -G Ninja
fi

cmake --build "$buildDir"
