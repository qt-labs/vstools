# Qt Visual Studio Tools

The Qt Visual Studio Tools integrate the Qt development tools into Microsoft Visual Studio. This
enables developers to use the standard Windows development environment without having to worry
about Qt-related build steps or tools.

<!--TOC-->
  - [Sources](#sources)
  - [Qt installation](#qt-installation)
    - [Building Qt from sources](#building-qt-from-sources)
    - [Toolset and platform](#toolset-and-platform)
  - [Build](#build)
    - [Requirements](#requirements)
    - [Environment variables](#environment-variables)
    - [Initialization](#initialization)
    - [Target platform](#target-platform)
  - [Debug](#debug)
  - [Documentation](#documentation)
<!--/TOC-->

## Sources

Use Git to check out the
[Qt Visual Studio Tools sources](https://code.qt.io/cgit/qt-labs/vstools.git), using one of the
following options:

    git clone --recurse-submodules git://code.qt.io/qt-labs/vstools.git

    git clone --recurse-submodules https://code.qt.io/qt-labs/vstools.git

Contributions to the Qt Visual Studio Tools project must be submitted to the
[`qt-labs/vstools`](https://codereview.qt-project.org/admin/repos/qt-labs/vstools) Gerrit
repository. For instructions on how to set up a Gerrit account and contribute to Qt projects, refer
to the wiki page ["Setting up Gerrit"](https://wiki.qt.io/Setting_up_Gerrit).

## Build

### Requirements

- Visual Studio 2022 version 17.14 or later, or Visual Studio 2026, with the following workloads:
    - Desktop development with C++
    - .NET desktop development
    - [Visual Studio extension development](https://docs.microsoft.com/en-us/visualstudio/extensibility/installing-the-visual-studio-sdk)
    - [Linux development with C++](https://devblogs.microsoft.com/cppblog/linux-development-with-c-in-visual-studio/)

The extension built with either version supports Visual Studio 2022 (17.14 or later) and Visual
Studio 2026, on x64 and on arm64.

### Visual Studio

Open `QtVsTools.sln`, let the NuGet restore finish (or run "Restore NuGet Packages" on the
solution), then build. A build that starts before the restore has finished fails in projects
such as `QtVsTools.QrcEditor`. The first build generates the files made from text templates
(`*_TT`, `*.tt`).

### Command line

From a Developer Command Prompt or Developer PowerShell, in the `QtVsTools` directory (the same
command in PowerShell and cmd):

    msbuild QtVsTools.sln -restore -p:Configuration=Release

From bash, call MSBuild by its path, for example:

    "/c/Program Files/Microsoft Visual Studio/2022/Professional/MSBuild/Current/Bin/MSBuild.exe" QtVsTools.sln -restore -p:Configuration=Release

The results are `QtVsTools.Package\bin\Release\QtVsTools.vsix` and
`QtMSBuild\bin\Release\QtMSBuild.zip`.

`Directory.Build.rsp` in the repository root makes these builds run in parallel with minimal
output; add `-v:n` for more.

### Version

`version.props` sets `QtProductVersion`, Major.Minor.Patch; the build adds a fourth part, see
[Shared/Version](../Shared/Version/README.md). The build writes the version to `version.log`,
which the text templates and Qt/MSBuild read.

## Tests

### Run

After a build, in the `QtVsTools` directory (PowerShell and cmd):

    dotnet test Tests\Test_QtVsTools.Core\bin\Release\Test_QtVsTools.Core.dll

bash:

    dotnet test Tests/Test_QtVsTools.Core/bin/Release/Test_QtVsTools.Core.dll

The other test projects in `Tests\` work the same way.

### Qt version

The Qt/MSBuild tests (`Tests\Test_QtMsBuild.Build`) build Qt projects and need a Qt
installation. They use the Qt version that the test projects resolve as `$(DefaultQtVersion)`:

1. The environment variable `DefaultQtVersion`, if set: the path of a Qt installation, or the
   name of a registered Qt version. Visual Studio, or the shell that runs the tests, passes it on
   to MSBuild.
2. Otherwise the value `DefaultQtVersion` in the registry key
   `HKEY_CURRENT_USER\Software\QtProject\QtVsTools\Versions`. If the environment variable
   `VSROOTSUFFIX` is set, the key is `...\QtVsTools\<VSROOTSUFFIX>\Versions` instead. Qt VS Tools
   writes this key when you register Qt versions in Visual Studio; an experimental instance
   registers them under its root suffix, for example `...\QtVsTools\Exp\Versions`, which a test
   run without `VSROOTSUFFIX` does not see.

For example, to run the tests against a Qt installation that is not registered:

    set DefaultQtVersion=C:\Qt\6.8.0\msvc2022_64

### Target platform

The tests build for the architecture of that Qt version, `QT_ARCH` in `mkspecs\qconfig.pri`:
`x64` for `x86_64`, `ARM64` for `arm64`. If it cannot be determined, they build for the
architecture of the machine. The test projects are written for x64; the tests retarget their
copies.

### Optional tests

- `QtQmlStaticPlugin` needs a static Qt build with Qt Quick, registered under the name
  `dev_static` in `HKEY_CURRENT_USER\Software\QtProject\QtVsTools\Versions`, without a root
  suffix. Otherwise the test is skipped.
- `BigSolution_Build` runs only if the test project is built with the conditional compilation
  symbol `ENABLE_TEST_BIGSOLUTION`. Otherwise the test is skipped.

## Debug

To debug the Qt Visual Studio tools extension, the
`QtVsTools.Package` project must be set as the
startup project. Also, the target binary for the debug session must
be set to the Visual Studio executable (`devenv.exe`), with the
option to start an
[experimental instance](https://docs.microsoft.com/en-us/visualstudio/extensibility/the-experimental-instance).

Follow these instructions to configure the solution for debug:

- In the solution explorer: right-click QtVsTools.Package > Set as
startup
- In the solution explorer: right-click QtVsTools.Package > Properties
- In the properties dialog: select the Debug page
- In the debug properties page, set the following options:
    - _Start external program_ = path to the Visual Studio executable
    (`devenv.exe`).
    - _Command line arguments_ = `/rootSuffix Exp`.

## Documentation

To build the Qt Visual Studio Tools documentation, run
`qmake && jom docs` from the `QtVsTools` directory.
You need to have `qdoc` and friends built already.

See the
[Qt documentation](https://wiki.qt.io/Building_Qt_Documentation) for
the prerequisites and steps to build Qt documentation from sources.
