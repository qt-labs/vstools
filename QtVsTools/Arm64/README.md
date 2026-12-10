<!--
Copyright (C) 2026 The Qt Company Ltd.
SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GFDL-1.3-no-invariants-only
-->

# Replacement of the ARM64 package

Qt VS Tools ships as one unified package for x64 and ARM64, under the identity of the former x64
package. Users of the ARM64 Marketplace listing ("Qt Visual Studio Tools 2022 ARM") have a package
of another identity, so they would not get the unified package as an update, and installing it
next to the ARM64 package would load the same Visual Studio package twice.

This project builds a small package under the identity of the ARM64 package, which those users get
as an update. It contains none of Qt VS Tools. Until the unified package is installed, it shows an
info bar and a command in the Extensions menu that download the unified package from the
Marketplace and start the VSIX installer, or open its Marketplace page. Once the unified package is
installed, it does nothing.

Its version, 3.99.0, only has to be above every release of the ARM64 package; it never changes.

## Build

The project is not part of a solution. From a Developer Command Prompt or Developer PowerShell, in
this directory:

    msbuild QtVsTools.Arm64.csproj -restore -p:Configuration=Release -p:Platform=AnyCPU

From bash, call MSBuild by its path, for example:

    "/c/Program Files/Microsoft Visual Studio/2022/Professional/MSBuild/Current/Bin/MSBuild.exe" QtVsTools.Arm64.csproj -restore -p:Configuration=Release -p:Platform=AnyCPU

The result is `bin\Release\qt-vsaddin-msvc2022-arm64-3.99.0.vsix`, named like the
releases of the ARM64 package.

## Release

Publish it to the ARM64 listing once the unified package is on the Marketplace, as "Install now"
downloads the latest version from there. Then deprecate the ARM64 listing.

`overview.md` is the description of the ARM64 listing.
