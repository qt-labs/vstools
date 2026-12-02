<!--
Copyright (C) 2026 The Qt Company Ltd.
SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GFDL-1.3-no-invariants-only
-->

# Qt Development Tools

This repository contains development tools and integrations for Qt. Each component has its own
directory with source code, build instructions, tests and licensing information.

## Components

- [Qt VS Tools](QtVsTools/) integrates Qt development tools into Microsoft Visual Studio.
  See the [Qt VS Tools README](QtVsTools/README.md) for build and development instructions.
- [Qt Bridge for C# extension](QtBridge/) adds Visual Studio support for Qt Bridge for C#
  projects. See the [Qt Bridge extension README](QtBridge/README.md).

## Build

`VsTools.sln` builds all components; their own solutions build one each. The requirements are
those of the components. From a Developer Command Prompt or Developer PowerShell, in this
directory (the same command in PowerShell and cmd):

    msbuild VsTools.sln -restore -p:Configuration=Release

From bash, call MSBuild by its path, for example:

    "/c/Program Files/Microsoft Visual Studio/2022/Professional/MSBuild/Current/Bin/MSBuild.exe" VsTools.sln -restore -p:Configuration=Release

In Visual Studio, set the extension to debug as startup project, F5 deploys it to the
experimental instance and starts that.

## Reporting problems

Report problems with the issue forms on GitHub or in the Qt bug tracker, see
[CONTRIBUTING.md](.github/CONTRIBUTING.md). Please attach the newest log of the extension from
`%LOCALAPPDATA%\QtProject\VisualStudio\Logs`: `qtvstools-*.log` for Qt VS Tools,
`qtbridge-*.log` for the Qt Bridge for C# extension. Each Visual Studio process writes its own
files; a new file starts after 4 MB, and the oldest files go once an extension has 20 MB.

## Contributing

For bug reports and code contributions, see [CONTRIBUTING.md](.github/CONTRIBUTING.md).
