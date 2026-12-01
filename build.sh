#!/bin/sh
# Сборка на Linux/macOS компилятором Mono.
set -e
cd "$(dirname "$0")"
mkdir -p dist
mcs -langversion:5 -sdk:4.5 -target:winexe -platform:anycpu -optimize+ -codepage:utf8 \
    -win32manifest:app.manifest -out:dist/ContentMaker.exe \
    -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
    src/*.cs
echo "OK: dist/ContentMaker.exe"
