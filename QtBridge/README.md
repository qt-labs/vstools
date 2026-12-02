<!--
Copyright (C) 2026 The Qt Company Ltd.
SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GFDL-1.3-no-invariants-only
-->

# Qt Bridge for C# Visual Studio extension

The Visual Studio extension for [Qt Bridge for C#](https://code.qt.io/cgit/qt/qtbridge-csharp.git)
adds project and item templates for Qt Bridge projects and QML language support for them. The
Qt Bridge runtime, generator, build tasks and NuGet package live in the qtbridge-csharp repository;
this directory holds only the Visual Studio integration.

## Layout

- `src/Qt.Bridge.CSharp.VisualStudio.Extension`: the VSIX.
- `src/Qt.Bridge.CSharp.VisualStudio.Core`: project detection and QML metadata, without Visual
  Studio types.
- `tests/`: unit tests for both.

## Build

Requirements: Windows, the .NET SDK and Visual Studio 2022 or later with the Visual Studio
extension development workload. The commands below work in PowerShell, cmd and bash.

Build the VSIX:

    dotnet build src/Qt.Bridge.CSharp.VisualStudio.Extension/Qt.Bridge.CSharp.VisualStudio.Extension.csproj -c Release -p:Platform=AnyCPU

The result is
`src/Qt.Bridge.CSharp.VisualStudio.Extension/bin/Release/net472/Qt.Bridge.CSharp.vsix`.

Run the tests:

    dotnet test tests/Test_Qt.Bridge.CSharp.VisualStudio.Core/Test_Qt.Bridge.CSharp.VisualStudio.Core.csproj -p:Platform=AnyCPU
    dotnet test tests/Test_Qt.Bridge.CSharp.VisualStudio.Extension/Test_Qt.Bridge.CSharp.VisualStudio.Extension.csproj -p:Platform=AnyCPU

The tests of the extension target .NET Framework and fail to load from long paths; use a short
checkout path if no test is found.

## Versions

- `QtProductVersion` in `src/Qt.Bridge.CSharp.VisualStudio.Extension/version.props`: the
  version of the extension, Major.Minor.Patch. The build adds a fourth part, see
  [Shared/Version](../Shared/Version/README.md).
- `QtBridgeTemplatesVersion` in the project file of the extension: the Qt Bridge templates
  package that the build downloads from NuGet and embeds in the VSIX. The package of that
  version must be published on nuget.org.

## License

The extension is available under the Qt Commercial License or the GNU Lesser General Public
License v3.0-only; see
[LICENSE.txt](src/Qt.Bridge.CSharp.VisualStudio.Extension/LICENSE.txt).
