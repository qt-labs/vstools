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

- `Build/Extension.props`: the build settings of the projects of an extension: C# 12, .NET
  Framework 4.8 without a framework folder in the output path, and a polyfill that C# 12 needs
  there. A project that needs another C# version or target framework sets it after the import;
  Qt/MSBuild stays on C# 5, since MSBuild compiles its tasks. `Build/Versions.props`, which
  `Extension.props` imports, holds only the versions of the Visual Studio SDK packages, for
  projects that keep their own C# version.
- `Version/Version.targets`: the version of an extension, see [Version](Version/README.md).
- `Logging/Logging.props`: the log of an extension (`ExtensionLog`): a trace source, one log
  file per extension and process in `%QT_VS_LOG_DIR%` or
  `%LOCALAPPDATA%\QtProject\VisualStudio\Logs` (a new file after 4 MB, at most 20 MB per
  extension, the oldest files go first), and from Info on an output pane of the extension.
  Each extension sets `ExtensionLog.Verbosity` from its log verbosity setting.
- `UserData/UserData.props`: the per-user data directory of the extensions
  (`QtUserDataPaths`), `%LOCALAPPDATA%\QtProject\VisualStudio`, with the logs and a directory
  per extension; `Logging.props` imports it.
- `Notifications/Notifications.props`: InfoBars in the main window, toasts, and entries in the
  Visual Studio Notifications tool window; Windows builds only. For the tool window an
  extension needs a `NotificationIdentity` of its own (provider service GUID, command set) and
  a `ToolWindowNotificationHost`. The tool window has no public API, so this part uses
  internal Visual Studio types by reflection.
- `WhatsNew/WhatsNew.props`: the What's New page in a WebView2 document tab, opened on the
  first start, and the announcement of an update by toast and Notifications entry; needs
  the notifications. An extension derives its own `WhatsNewWindowPane` (window GUID,
  caption) and passes a `WhatsNewIdentity` (page, texts, ids of the durable actions) and an
  `IWhatsNewState` that stores the versions seen to a `WhatsNewService`.

## Tests

    dotnet test tests/Test_Qt.VisualStudio.Shared/Test_Qt.VisualStudio.Shared.csproj -p:Platform=AnyCPU

The command works in PowerShell, cmd and bash.

## License

The code is available under the Qt Commercial License or the GNU Lesser General Public
License v3.0-only.
