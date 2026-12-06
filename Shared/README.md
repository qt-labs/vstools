<!--
Copyright (C) 2026 The Qt Company Ltd.
SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GFDL-1.3-no-invariants-only
-->

# Shared code of the Qt extensions

Code that several Qt extensions for Visual Studio use. An extension imports the `.props` or
`.targets` file of a part, which compiles its sources into the extension as internal types. The
extensions share the code, but no assembly, so that each one can be installed and updated on its
own.

## Parts

- `Version/Version.targets`: the version of an extension, see [Version](Version/README.md).
- `Logging/Logging.props`: the log of an extension (`ExtensionLog`): a trace source, one log
  file per extension and process in `%QT_VS_LOG_DIR%` or
  `%LOCALAPPDATA%\QtProject\VisualStudio\Logs` (a new file after 4 MB, at most 20 MB per
  extension, the oldest files go first), and from Info on an output pane of the extension.
  Each extension sets `ExtensionLog.Verbosity` from its log verbosity setting.
- `UserData/UserData.props`: the per-user data directory of the extensions
  (`QtUserDataPaths`), `%LOCALAPPDATA%\QtProject\VisualStudio`, with the logs and a directory
  per extension; `Logging.props` imports it.

## Tests

    dotnet test tests/Test_Qt.VisualStudio.Shared/Test_Qt.VisualStudio.Shared.csproj -p:Platform=AnyCPU

The command works in PowerShell, cmd and bash.

## License

The code is available under the Qt Commercial License or the GNU Lesser General Public
License v3.0-only.
