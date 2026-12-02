# Qt Bridge C# Visual Studio Extension

## Purpose

This project is the Visual Studio extension that activates QML Language Server support for
Qt Bridge C# projects. It is built on the new Visual Studio Extensibility SDK
(`Microsoft.VisualStudio.Extensibility`) and hosts the language server, manages its lifecycle,
and wires together the detection, installation, and metadata components from the Core library.

The extension is the thin integration layer. All domain logic - project detection, language
server installation, and metadata file handling - lives in the Core library and is consumed
here through the DI container.

---

## Architecture Overview

```
ExtensionEntrypoint (DI root)
  │
  |- IExtensionLog (Shared/Logging)     <- BridgeLog: TraceSource, log file, output pane
  |- Notifications/IInfoBarNotificationService <- rate-limited VS InfoBar messages
  |- Settings/QmlLanguageServer/QmlLanguageServerContributions <- VS settings + observer
  |- Settings/QmlLanguageServer/IQmlLanguageServerSettingsProvider <- version-adaptive access
  │    |- ExtensibilityQmlLanguageServerSettingsProvider (VS 2026+: wraps generated observer)
  │    |- VsSdkQmlLanguageServerSettingsProvider (VS 2022: QmlLanguageServerOptionsPage)
  │
  |- ExtensionPackage (AsyncPackage)    <- VSSDK package hosting the VS 2022 DialogPage
  │    |- QmlLanguageServerOptionsPage  <- Tools > Options page (VS 2022 only)
  │
  |- QmlLanguageServer/
  │    |- QmlLanguageServerProvider    <- LanguageServerProvider (VS SDK)
  │    │    |- IExtensionLog           <- all provider diagnostics
  │    │    |- IInfoBarNotificationService <- install / launch / metadata errors
  │    │    |- IProjectContextService  <- active doc, project, config
  │    │    |- IQtBridgeProjectService <- Qt Bridge project detection
  │    │    |- IQmlMetadataReader      <- reads qtbridge-qml.ide.json
  │    │    |- IQmlMetadataWatcher     <- polls for metadata file changes
  │    │    |- IQmlLanguageServerInstaller <- download/cache qmlls binary
  │    │    |- IQmlLanguageServerSettingsProvider <- settings snapshot
  │    │
  │    |- QmlLanguageServerProvider.Logging.cs
  │    │                               <- qmlls process log configuration
  │    |- QmlLanguageServerTransportPipe
  │    │                               <- IDuplexPipe wrapping the qmlls process
  │    │    |- IExtensionLog           <- transport relay diagnostics
  │    |- QmlLanguageServerTransportPipe.Logging.cs
  │    │                               <- LSP traffic file logging
  │    |- LspByteBuffer                <- LSP frame/body extraction helper
  │    |- Contracts/Lsp.cs             <- LSP notification/request DTOs
  │    |- Contracts/ProjectAssets.cs   <- project.assets.json DTOs
  │
  |- QmlMetadataWatcher (Extension)    <- IQmlMetadataWatcher implementation
  │    |- IExtensionLog                <- watcher error reporting
  │
  |- QtBridgeStatusCommand             <- Extensions menu diagnostic command
  │
  |- DteProjectContextService          <- DTE-backed IProjectContextService
```

---

## Design Principles

**The extension is the composition root, not the logic owner.**
`ExtensionEntrypoint` registers all Core library services as singletons and nothing more.
No business logic lives in the extension layer - it delegates everything to the Core
interfaces. This keeps the extension thin and the Core library independently testable.

**Logging is centralised behind `IExtensionLog`.**
All extension components receive an `IExtensionLog` through the DI container rather than
depending directly on `TraceSource` or the VS output channel API. `IExtensionLog` and its
implementation `ExtensionLog` come from `Shared/Logging`; `BridgeLog` creates them. Every entry
goes to the `TraceSource` (captured by the VS diagnostics log) and to the log file
`qtbridge-*.log` in `%LOCALAPPDATA%\QtProject\VisualStudio\Logs`; `Info`, `Warning`, and
`Error` entries also go to the "Qt Bridge for C#" VS output channel, so developers see important
events without opening a log. The output channel is also the reason the `IQmlMetadataWatcher`
implementation lives in the extension rather than in Core: the watcher needs to report errors
through `IExtensionLog`, and `IExtensionLog` carries a dependency on Visual Studio output
infrastructure that must not leak into the Core library.

**QML language server file logging is configured per qmlls session.**
The optional qmlls process log and LSP traffic log are Visual Studio settings, not general
extension logging. `QmlLanguageServerContributions` contributes the settings UI and generates
a settings observer. `QmlLanguageServerProvider` reads one snapshot in
`CreateServerConnectionAsync`, resolves configured log directories to fixed file names, uses
the qmlls file path to add `--verbose -l <path>` to the command line when process logging is
enabled, and passes the same immutable configuration snapshot to
`QmlLanguageServerTransportPipe`. The transport writes raw framed LSP bodies only when LSP
traffic logging is enabled. This keeps routine diagnostics behind `IExtensionLog` while
making high-volume protocol logs an explicit opt-in.

**A settings change restarts qmlls.**
`IQmlLanguageServerSettingsProvider.Changed` fires when the settings may have changed: on VS
2026+ from the generated observer, which also fires once on subscription, and on VS 2022 when
`QmlLanguageServerOptionsPage` is applied. The provider reads a new snapshot and restarts qmlls
only if it differs from `QmlLanguageServerTransportPipe.Options` of the running session.

**`Enabled` is the lifecycle switch.**
The VS Extensibility SDK activates and deactivates a `LanguageServerProvider` by reading its
`Enabled` property. The provider sets `Enabled = true` when at least one Qt Bridge project is
loaded, and `Enabled = false` otherwise. To restart the server (e.g., after a build produces new
metadata), the provider sets `Enabled = false`, waits until VS has closed the current connection
(`QmlLanguageServerTransportPipe.Closed`, at most 30 s), and then re-evaluates the enabled
state, which sets `Enabled = true` again and triggers a fresh `CreateServerConnectionAsync`
call. Waiting for the close matters: an enable that arrives earlier does not start a new
session, and open documents then stay without a server until they are reopened. While a restart
runs, `RefreshEnabledStateAsync` leaves `Enabled` alone; it checks this under the lock that also
guards the start of a restart.

**The server starts unconditionally; metadata is injected after initialization.**
The server is launched as soon as any Qt Bridge project is detected in the solution. Metadata
is not required at startup. Before launch the provider resolves import paths from two sources:
the Qt Bridge NuGet package's `tools/qt/qml` directory when the package contains bundled Qt
(located via `project.assets.json` without requiring a build), and the import path lists from any
projects that have already been built. This ensures standard Qt modules such as `QtQuick` resolve
from the moment the server starts when bundled Qt is available. Per-project
`workspace/didChangeWorkspaceFolders` and `$/addBuildDirs` notifications are then sent after the
LSP handshake completes and again whenever the metadata file changes. This removes the hard
dependency on metadata being present at launch and allows the server to cover multiple projects in
one session without restarting.

**Active document takes precedence over selected project.**
When `CreateServerConnectionAsync` resolves which project to configure the server for, it
checks the active document first. If a document is open and it does not belong to a Qt Bridge
project, the method returns `null` immediately - the selected project is never consulted.
This prevents the provider from starting a server configured for a Qt Bridge project when
the active document belongs to a different project type that also uses `.qml` files.
The selected project is only used as a fallback when no document is open (e.g., when setting
up the metadata watcher from Solution Explorer).

**Per-project workspace registration covers the full solution.**
After the LSP handshake the provider sends two notifications per project:
`workspace/didChangeWorkspaceFolders` registers the project source root as a workspace
folder so qmlls tracks all `.qml` files under it, and `$/addBuildDirs` maps that source root
to the Qt-native build directories where `.qt/.qmlls.build.ini` lives. Together these give
qmlls coverage of both generated and user-authored QML files. The transport pipe delivers
these via an `EnqueueNotification` channel that is drained immediately after `initialized`
arrives - without waiting for VS to send another message - so the server is fully configured
before the first document request.

**The build publishes qmlls-ready output; the extension only waits for it.**
The Qt Bridge build (`QtBridgePrepareQmlBuildMetadata` in `build/Qt.Bridge.targets`) patches
`.qt/.qmlls.build.ini` with a project-source-root alias, writes
`.qt/qtbridge_project_sources.qrc`, validates that the generated `.qmltypes` files exist, and
only then writes the ready marker named by `qmlLanguageServer.readyFile` in
`qtbridge-qml.ide.json`. The marker is deleted at the start of every native build. The extension
does not patch or inspect any of these files itself.

**Injection is deferred until the ready marker exists.**
After a build, `qtbridge-qml.ide.json` may appear before the native build has finished.
Injecting at that point would let qmlls load incomplete build settings into the running
session. `TryInjectProjectAsync` therefore injects only once the ready marker exists.
`readyFile` is a required metadata field, so metadata without it fails to read. Until the
marker appears, the project's `BuildSettingsMonitor` retries `TryInjectProjectAsync` whenever
the marker's signature changes.

**Metadata change defers restart until build output is ready.**
When the metadata watcher fires, or the ready marker changes after a successful injection, the
provider sets `RestartWhenIniReady = true` on the project entry and calls
`TryInjectProjectAsync` rather than restarting immediately. Once the ready marker exists,
`TryInjectProjectAsync` detects the flag, clears it, and calls `RestartServerAsync` to toggle
`Enabled` as described above. The fresh qmlls process reads the new build settings
without any cached state. A restart is required because qmlls does not reparse documents that
are already open when it receives new build directories.

**DTE is abstracted behind an interface.**
All Visual Studio IDE state - active project, active document, active build configuration,
platform, loaded projects, file ownership - is accessed through `IProjectContextService`.
The concrete implementation (`DteProjectContextService`) uses the DTE automation API.
This keeps `QmlLanguageServerProvider` free of DTE references and replaceable with
SDK-native equivalents as the VS Extensibility SDK adds new capabilities over time.

**Context changes are debounced.**
DTE fires multiple events in quick succession when a solution opens, closes, or a document
is switched. `DteContextSubscription` runs all events through a 250 ms debounce timer so
`RefreshEnabledStateAsync` is invoked once per burst, not dozens of times.

**In-process hosting is required.**
`RequiresInProcessHosting = true` is set on the extension configuration because the
implementation needs `ThreadHelper.JoinableTaskFactory` (to marshal between background
threads and the VS main thread) and DTE (which is only available in-process). Out-of-process
hosting cannot satisfy either dependency.

---

## Components

### `ExtensionEntrypoint`

The extension entry point. Subclasses `Microsoft.VisualStudio.Extensibility.Extension` and
overrides `InitializeServices` to register all services as singletons. This is the only place
where concrete types are bound to their interfaces. The registration order reflects the
dependency graph: `IExtensionLog` and `IInfoBarNotificationService` are registered first as they are
consumed by several other services, including the extension-layer `QmlMetadataWatcher`.

At startup, `InitializeServices` checks whether the host supports the newer Visual Studio
Extensibility path by reading `FileMajorPart` from the running `devenv.exe`. Versions below 18
(VS 2022 and older) take the VSSDK path; version 18 and above (VS 2026+) take the new
extensibility path:

- **VS 2026+**: `AddSettingsObservers()` is called to register the source-generated observer,
  and `ExtensibilityQmlLanguageServerSettingsProvider` is bound to
  `IQmlLanguageServerSettingsProvider`. This provider wraps the generated
  `QmlLanguageServerCategoryObserver`.
- **VS 2022 and older**: `AddSettingsObservers()` is not called.
  `VsSdkQmlLanguageServerSettingsProvider` is bound to `IQmlLanguageServerSettingsProvider`.
  This provider reads settings from `ExtensionPackage.QmlLanguageServerPage` (the `DialogPage`
  hosted by the companion `AsyncPackage`).

---

### `ExtensionPackage`

A VSSDK `AsyncPackage` that hosts the `QmlLanguageServerOptionsPage` DialogPage for VS 2022. It
is registered via `[PackageRegistration]` and `[ProvideOptionPage]`, both of which emit entries
into the generated `.pkgdef`. The `[ProvideOptionPage]` attribute sets `IsInUnifiedSettings =
true` so VS 2026 treats the registration as superseded by the new extensibility settings
contribution and suppresses the duplicate sidebar entry and migration banner.

`InitializeAsync` calls `GetDialogPage` to eagerly create and cache the
`QmlLanguageServerOptionsPage` instance in the static `QmlLanguageServerPage` property.
`VsSdkQmlLanguageServerSettingsProvider` reads from this property; if the package has not been
initialized yet when settings are first requested, it force-loads the package via
`IVsShell.LoadPackage`.

On VS 2026+ this package is still registered in the `.pkgdef` (it cannot be conditionally
excluded from a static attribute), but `VsSdkQmlLanguageServerSettingsProvider` is never
registered in DI so `QmlLanguageServerPage` is never read.

---

### `IExtensionLog` / `ExtensionLog`

A lightweight logging abstraction with four severity levels: `Verbose`, `Info`, `Warning`,
and `Error` (the last optionally accepting an `Exception`). All extension components receive
this through the DI container.

`ExtensionLog` is the only implementation. It writes to two outputs simultaneously:

- **`TraceSource`** - all four severity levels. The VS Extensibility SDK injects the
  `TraceSource`; `ExtensionLog` adds a `DefaultTraceListener`, sets the switch level to
  `Verbose`, and maps each severity to the corresponding `TraceEventType`. These entries
  appear in the VS diagnostics log.
- **VS output channel** ("Qt Bridge for C#") - `Info`, `Warning`, and `Error` only.
  `Verbose` entries are not forwarded here to keep routine diagnostics out of the pane
  visible to users.

Exception details are appended to the message string in both outputs when present.

---

### `IInfoBarNotificationService` / `InfoBarNotificationService`

A rate-limited InfoBar notification service. `ShowInfoAsync`, `ShowWarningAsync` and
`ShowErrorAsync` each accept a string `key` and a message. `InfoBarNotificationService` maintains
a `HashSet<string>` of previously shown keys; if the same key is presented a second time,
the InfoBar is not shown again for the lifetime of the extension session. This prevents the
same error (e.g. a missing asset or a failed installation) from spawning repeated InfoBar
banners across server restart cycles. The service also tracks currently open keyed InfoBars
so callers can dismiss a still-visible notification when the underlying condition clears.

Each notification is also forwarded to `IExtensionLog` at the corresponding severity level
so the event is captured in the diagnostics log even if the user dismisses the InfoBar.

---

### `QmlMetadata/QmlMetadataWatcher`

The extension-layer implementation of `IQmlMetadataWatcher` (the interface is defined in
Core). It takes `IExtensionLog` as a constructor parameter and adds two capabilities over
what a Core-only implementation could provide:

- **Callback errors are caught and logged.** If the `OnMetadataChanged` callback throws, the
  exception is logged via `IExtensionLog.Error` instead of silently terminating the poll loop.
- **Timestamp-read failures are logged with deduplication.** If `FindMetadataFilePath` or the
  file-system read fails, the error is logged once. Subsequent poll ticks that produce the
  same error are suppressed to avoid flooding the log every two seconds.

---

### `QmlDocumentTypes`

A static `[VisualStudioContribution]` that registers the `qml` document type for `.qml`
files, derived from `LanguageServerBaseDocumentType`. This registration is what allows
`QmlLanguageServerProvider` to declare a `DocumentFilter` so VS routes `.qml` documents
to this provider.

---

### `Settings/QmlLanguageServer/`

This folder groups all settings-related types for the QML language server.

**`QmlLanguageServerContributions`** defines the Visual Studio settings category
"QML Language Server". `semanticTokenDeltasEnabled` (default off) keeps the semantic token
delta support and the token modifiers of qmlls; otherwise `SemanticTokenCapabilitiesFilter`
removes them. The other settings control optional file logging:

- `qmllsLogEnabled` and `qmllsLogDirectory` control the qmlls process log written by qmlls
  itself when the provider launches the process with `--verbose -l <path>`. The extension
  writes this log as `qtbridge-qmlls.log` in the configured directory.
- `lspLogEnabled` and `lspLogDirectory` control extension-side logging of LSP traffic passing
  through `QmlLanguageServerTransportPipe`. The extension writes this log as
  `qtbridge-lsp.log` in the configured directory.

The two logs are independent. A log whose directory is empty or cannot be created stays off;
the provider writes a warning to the output pane at server launch and keeps all other
settings.

The directory settings use `Setting.FormattedString` with `SettingStringFormat.DirectoryPath`,
which is the correct API per the extensibility documentation. However, the SDK source generator
emits `"format": "directoryPath"` for this type, whereas the VS settings renderer requires
`"format": "path"` and `"pathKind": "folder"` (the schema used by built-in extensions such as
CMake and Copilot). `build/PatchSettingsRegistration.targets` defines an inline MSBuild C# task
(`PatchSettingsRegistrationJson`) that replaces the generator-emitted `"format"` value and adds
`"pathKind"` after each build. The specific setting IDs and replacement values are declared as
`SettingsRegistrationPatch` items in the project file with `<Replace>true</Replace>`, keeping
the patch data on the calling side and the task itself generic.

The category sets `GenerateObserverClass = true`, so the VS Extensibility SDK generates
`QmlLanguageServerCategoryObserver`.

**`IQmlLanguageServerSettingsProvider`** is the interface through which
`QmlLanguageServerProvider` reads a `QmlLanguageServerOptions` snapshot. The interface
decouples the provider from the VS-version-specific settings mechanism. Two implementations
exist:

- **`ExtensibilityQmlLanguageServerSettingsProvider`** (VS 2026+) — wraps the source-generated
  `QmlLanguageServerCategoryObserver` and reads current values directly from its properties.
- **`VsSdkQmlLanguageServerSettingsProvider`** (VS 2022) — reads settings from
  `ExtensionPackage.QmlLanguageServerPage`, force-loading the `AsyncPackage` via
  `IVsShell.LoadPackage` if it has not yet been initialized by VS.

**`QmlLanguageServerOptions`** is the immutable per-session snapshot of the category, and
`Default` is used when settings are unavailable. The pipe reads `SemanticTokenDeltasEnabled`
from it. Its **`LoggingOptions`** hold the qmlls process logging and LSP traffic logging
settings. The `Create` factory creates the configured log directories and resolves the full log
file paths.

**`QmlLanguageServerOptionsPage`** is a `DialogPage` that exposes the settings as
grid-editable properties. It is hosted by `ExtensionPackage` and is used only on VS 2022.
The `[ProvideOptionPage]` attribute on `ExtensionPackage` carries `IsInUnifiedSettings = true`
so VS 2026 suppresses the DialogPage entry in its unified settings sidebar and does not show a
migration banner alongside the new extensibility settings contribution.

`Compatibility/CompilerServices.cs` supplies small compatibility types required by records and
the settings source generator when targeting .NET Framework 4.7.2.

---

## QML Language Server Feature Folder

The qmlls integration lives under `QmlLanguageServer/`. The folder groups the Visual Studio
language-server provider, the transport pipe, protocol helpers, and serializer contracts so
the extension root stays limited to composition and cross-cutting extension services.

`Contracts/Lsp.cs` contains the DTOs used to serialize LSP notifications and injected
requests. `Contracts/ProjectAssets.cs` contains only the subset of `project.assets.json`
needed to locate the Qt Bridge package's bundled `tools/qt/qml` directory when present. These are
implementation contracts for serialization, not domain models.

`LspByteBuffer` is a feature-local helper that accumulates raw stream bytes and extracts
complete LSP messages. The transport uses it for outbound message forwarding and, when LSP
logging is enabled, for inbound method/body extraction.

---

### `QmlLanguageServerProvider`

The central piece of the extension. Extends `LanguageServerProvider` and manages the full
lifecycle of the QML Language Server:

**Per-project registry.**
The provider maintains a `Dictionary<string, ProjectEntry>` (keyed by project file path)
protected by a lock. Each `ProjectEntry` holds an `IDisposable` watcher, the project
directory, the config key, and four state fields:
- `BuildDirsInjected` - `true` once workspace and build-dir notifications have been sent
  for this project in the current server session. Prevents duplicate injections when multiple
  code paths race to register the same project. Reset to `false` at the start of each new
  server session.
- `MissingMetadataNotified` - `true` once the "build project X for full QML support" InfoBar
  has been shown for this project. Prevents the banner from repeating on every poll tick.
- `RestartWhenIniReady` - set by `OnProjectMetadataChanged` to signal that the server should
  be restarted once the build output is fully ready. Cleared by `TryInjectProjectAsync` when
  it detects all readiness checks pass.
- `BuildSettingsMonitor` - polls the build's ready marker once per second by comparing its
  file signature (exists, last-write time, length). Retries `TryInjectProjectAsync` while the
  project is not injected, and schedules a restart when the marker changes after an
  injection. Started when the project is registered and disposed when the project is unloaded
  or its entry is displaced by a config change. Polling a single file avoids reacting to
  unrelated CMake, Ninja, and Qt build noise.

**Enabled-state management.**
On construction, and whenever the VS context changes (project selection, document open,
solution load/close), `RefreshEnabledStateAsync` is called. It checks whether any loaded
project is a Qt Bridge project and sets `Enabled` accordingly. When enabling, it immediately
registers the active project and all other loaded Qt Bridge projects via
`EnsureProjectRegisteredAsync`, which starts per-project metadata watchers and triggers
`TryInjectProjectAsync` for any project that has not yet been injected.

**`CreateServerConnectionAsync`.**
Called by the VS SDK when `Enabled` is `true`. The sequence is:

1. Ensure qmlls is installed via `IQmlLanguageServerInstaller`. A
   `QmlLanguageServerInstallException` is caught, logged with its typed `Error` kind, and
   a per-error-kind InfoBar error is shown via `IInfoBarNotificationService` (keyed so the same
   failure is not re-shown on restart). The method returns `null` on any install failure.
   If the installer fell back to the installed version, its `UpdateError` is logged as a
   warning and the server starts with that version.
2. Collect import paths from three sources across all loaded Qt Bridge projects, deduplicated:
   - **Configured Qt**: `QtBridgeQtDirResolver` (Core) resolves the project's `QtDir` property,
     falling back to the `QTDIR` environment variable, and adds `<QtDir>/qml` if it exists.
     `QtInstallRoot` is deliberately ignored; it shall only used to build the NuGet packages,
     and users configure Qt via `QtDir`. This path comes first, because MSBuild also
     prefers an explicit `QtDir` over bundled Qt. Packages without bundled Qt, such as
     win-arm64, depend on it until the first build has written metadata.
   - **Bundled NuGet package path**: reads `obj/project.assets.json` for each project, locates the
     Qt Bridge package entry in the `libraries` map, resolves it via `packageFolders`, and
     returns `<folder>/<path>/tools/qt/qml` if that directory exists. This works without a
     prior build when the package contains bundled Qt and ensures built-in Qt types resolve
     immediately.
   - **Built metadata paths**: reads `qtbridge-qml.ide.json` for each project that has one
     and adds its `ImportPaths` list.
   Deduplication uses a normalized full-path key (resolved via `Path.GetFullPath`, trailing
   separator stripped, forward-slash normalized, case-insensitive) while the original path
   text is preserved for the qmlls `-I` command-line arguments. This handles the same
   directory appearing with different slash or casing forms from package metadata and
   generated project metadata.
   Each resolved path is logged at `Info` level; a "no paths found" entry is logged if the
   scan produces nothing.
   The same scan reads `qmlLanguageServer.disableCMakeCalls` from each project's metadata.
   `--no-cmake-calls` is passed if any project sets it, as in the VS Code extension. When no
   project has readable metadata yet, the flag is passed as well, matching the metadata
   default of `true`.
3. Resolve the active project context (directory, project file path, config key).
4. Read a `QmlLanguageServerOptions` snapshot via
   `IQmlLanguageServerSettingsProvider.GetOptionsAsync`.
   If the settings cannot be read, the defaults are used for this server session and startup
   continues.
5. Launch the qmlls process with `--no-cmake-calls` (see step 2), the collected import paths,
   and, when enabled, `--verbose -l <path>` for the qmlls process log. A
   `QmlLanguageServerLaunchException` is caught, an error notification is shown, and the
   method returns `null`. On success, stores the pipe as `activePipe`.
6. Reset `BuildDirsInjected` on all existing registry entries (they belong to the previous
   server session) and re-inject workspace/build-dir context for every previously registered
   project, then register and inject the active project.

**`TryInjectProjectAsync`.**
Reads and validates the metadata for a registered project, then checks that the file named by
`qmlLanguageServer.readyFile` exists. If the metadata has no `readyFile`, or the marker does not
exist yet, injection is reset and the project's `BuildSettingsMonitor` retries once the marker
appears. Once the marker exists and `RestartWhenIniReady` is set, the method clears the flag
and calls `RestartServerAsync` instead of injecting into the current session.
Otherwise it enqueues `workspace/didChangeWorkspaceFolders` and `$/addBuildDirs` on the
active pipe.

If no metadata file exists, a "build project X" InfoBar is shown once (controlled by
`MissingMetadataNotified`). If the active pipe changed while awaiting async work,
`BuildDirsInjected` is reset so the next session retries. On successful injection,
the provider dismisses any still-open missing-build InfoBar for that project.

**`OnProjectMetadataChanged`.**
Called by each project's `IQmlMetadataWatcher` when the metadata file timestamp changes.
Resets `BuildDirsInjected`, sets `RestartWhenIniReady`, and calls `TryInjectProjectAsync`. The
actual server restart is deferred until `TryInjectProjectAsync` sees the build's ready marker.
If `Enabled` is already `false`, calls `RefreshEnabledStateAsync` to re-attempt activation
instead.

**Logging partial.**
`QmlLanguageServerProvider.Logging.cs` contains the process-log reset helper. Log directory
creation and file path resolution live in `LoggingOptions.Create` (in
`Settings/QmlLanguageServer/LoggingOptions.cs`). The provider resets each configured qmlls log
file once per extension process before passing the path to qmlls, avoiding unbounded append
growth across server restarts while preserving later entries from the same session.

---

### `QmlLanguageServerTransportPipe`

Implements `IDuplexPipe` by wrapping the qmlls `Process`. It owns two background tasks, two
`System.IO.Pipelines.Pipe` instances, and an `InjectedMessageQueue` holding an unbounded
`Channel<byte[]>` of extension notifications plus a `TaskCompletionSource<bool>`
(`serverInitializedSource`) that marks the end of the LSP handshake.

**`EnqueueNotification(json)`** queues a notification for delivery to qmlls (VS → process
direction). The notification is held until after `initialized` arrives, then delivered without
waiting for VS to send additional traffic.

VS answers each server-initiated `workspace/semanticTokens/refresh` request with an extra,
non-standard `NotificationReceived` notification. The transport forwards it unchanged; qmlls
ignores it but logs `Unknown notification with method NotificationReceived` to stderr, which
shows up in the output pane. This is expected and not filtered on purpose.

**`BuildWorkspaceFolderNotification(folderUri, add)`** and
**`BuildAddBuildDirsNotification(folderUri, buildDirs)`** are internal static helpers that
serialize the respective notification DTOs to JSON using `DataContractJsonSerializer`.
The provider calls these and hands the results to `EnqueueNotification`.

**`RelayFromProcessAsync`** reads qmlls stdout and forwards bytes to the VS-facing read pipe.
Unless `semanticTokenDeltasEnabled` is set, `SemanticTokenCapabilitiesFilter` removes the
semantic token delta support and the token modifiers from the server capabilities, so that VS
requests the full tokens on each change. With deltas, VS loses the highlighting while typing
until the document is reopened. After the capabilities, bytes pass unchanged. When LSP file
logging is enabled, it also parses incoming messages through `LspByteBuffer` and writes the
method and body to the configured log file. Parsed method names are still written to
`IExtensionLog.Verbose`.

**`RelayToProcessAsync`** reads from the VS-facing write pipe and forwards bytes to qmlls
stdin. It signals `serverInitializedSource` when the `initialized` notification passes
through. After the handshake it enters a select loop that drains `pendingNotifications` (the
extension-to-qmlls notification queue) without waiting for VS to send a message.

**`LspByteBuffer`** is a feature-local helper that accumulates raw bytes from an LSP stream and
extracts complete framed messages (`Content-Length: N\r\n\r\n<body>`). Both relay tasks use
it - the from-process task for optional LSP file logging, the to-process task to detect the
`initialized` notification and to log outbound methods. `TryExtractBody` is a static helper
used by the method extraction and traffic logging to reach the JSON body without re-parsing
the header.

**Logging partial.**
`QmlLanguageServerTransportPipe.Logging.cs` contains the optional LSP traffic log writer.
It resets each configured traffic log once per extension process, uses a per-path lock for
append operations, and silently ignores file I/O failures so logging cannot break the LSP
transport. Each log entry contains a timestamp, direction, method name or `response`, byte
count, and the LSP message body.

`Dispose` cancels both relay tasks, waits up to 500 ms (via `JoinableTaskFactory.Run` to
avoid deadlocking the VS main thread), kills the process if it has not exited, and releases
all resources.

---

### `QtBridgeStatusCommand`

A diagnostic `Command` placed in the Extensions menu. When invoked, it resolves the active
project or selected item, calls `IQtBridgeProjectService.TryGetMetadataForPathAsync`, and
displays the formatted `QtBridgeProjectMetadata` summary (from `QtBridgeProjectSummaryFormatter`)
in a VS prompt dialog. If no Qt Bridge project context is found it shows a plain "not found"
message. Intended for developer diagnostics, not end-user workflows.

---

### `IProjectContextService` / `DteProjectContextService`

`IProjectContextService` defines the contract for querying VS IDE state:

| Method | Returns |
|---|---|
| `GetActiveProjectPathAsync` | Path of the project selected in Solution Explorer |
| `GetActiveDocumentPathAsync` | Path of the currently open document |
| `GetActiveConfigurationAsync` | Active solution build configuration name (e.g. `Debug`) |
| `GetActivePlatformAsync` | Active solution platform name (e.g. `x64`, `Any CPU`) |
| `GetOwningProjectPathAsync` | Project that owns a given file path |
| `GetLoadedProjectPathsAsync` | All project paths loaded in the current solution |
| `SubscribeToContextChanged` | Event subscription with debounce; returns `IDisposable` |

`DteProjectContextService` implements this using the DTE2 automation API. All DTE calls
require the VS main thread (`SwitchToMainThreadAsync` or `ThrowIfNotOnUIThread`).

`DteContextSubscription` (private nested class) subscribes to DTE `SolutionEvents`
(opened, closed, project added/removed/renamed) and `DocumentEvents` (document opened).
All events are funnelled through a 250 ms `Timer`-based debounce before invoking the caller's
callback. This prevents rapid re-evaluation when VS fires multiple events for a single
user action.

> **Note:** The DTE dependency is a known limitation of the current VS Extensibility SDK. The
> code is structured to make it straightforward to replace DTE-backed methods with SDK-native
> equivalents as they become available. See the `TODO` remarks in `DteProjectContextService`
> for the specific tracking issues.

---

## Typical Activation Flow

```
VS loads solution containing one or more Qt Bridge projects
  │
DteContextSubscription fires (solution opened)
  -> debounce 250 ms
  -> RefreshEnabledStateAsync()
  │
  |- ShouldEnableForActiveContextAsync()
  │    checks active project / document / loaded projects via IQtBridgeProjectService
  │    -> true
  │
  |- EnsureProjectRegisteredAsync() for active project and all loaded Qt Bridge projects
  │    IQmlMetadataWatcher.Watch(projectDirectory, configKey, OnProjectMetadataChanged)
  │    TryInjectProjectAsync() [no-op: activePipe is still null]
  │
  |- Enabled = true  (VS SDK calls CreateServerConnectionAsync)
       │
       |- IQmlLanguageServerInstaller.EnsureInstalledAsync()  -> executable path
       |- ResolveStartupSettingsAsync()  -> <QtDir>/qml + bundled NuGet tools/qt/qml + metadata import
       │                                    paths, disableCMakeCalls
       |- ResolveActiveProjectContextAsync()  -> (dir, projectFile, configKey)
       |- ReadLoggingConfigAsync()  -> qmlls process log + LSP traffic log settings
       │
       |- LaunchQmlLanguageServer()
       │    Process.Start(qmlls, [--no-cmake-calls] [--verbose -l path] [-I ...])
       │    -> QmlLanguageServerTransportPipe (IDuplexPipe)
       │         RelayFromProcessAsync  [background]
       │         RelayToProcessAsync    [background]
       │
       |- activePipe = pipe; reset BuildDirsInjected on all registry entries
       │
       |- TryInjectProjectAsync() for each previously registered project
       |- EnsureProjectRegisteredAsync() for active project
            TryInjectProjectAsync():
              FindMetadataFilePath() -> read -> validate
                success: EnqueueNotification(workspace/didChangeWorkspaceFolders)
                          EnqueueNotification($/addBuildDirs)
                missing: ShowInfoAsync("build project X for full QML support") [once]
```

```
LSP handshake completes (VS sends 'initialized')
  │
RelayToProcessAsync detects 'initialized'
  -> drains pendingNotifications channel immediately
       -> sends workspace/didChangeWorkspaceFolders to qmlls stdin
       -> sends $/addBuildDirs to qmlls stdin
  -> enters select loop: drains channel whenever VS is not sending a message
```

```
Developer builds the project (or a second project is visited)
  │
Case A: metadata file changes for a registered project
  QmlMetadataWatcher poll fires (up to 2 s later)
  -> OnProjectMetadataChanged()
  -> reset BuildDirsInjected for that project
  -> set RestartWhenIniReady
  -> TryInjectProjectAsync()
       waits until the build's qmlls ready marker exists
  -> Enabled = false  (VS SDK shuts down qmlls)
  -> await Task.Delay(500)
  -> Enabled = true   (VS SDK calls CreateServerConnectionAsync again)
       -> CreateServerConnectionAsync re-injects all registry entries with fresh metadata

Case B: user opens a .qml file in a project not yet registered
  -> CreateServerConnectionAsync detects project not in registry
  -> EnsureProjectRegisteredAsync() starts a new watcher for that project
  -> TryInjectProjectAsync() sends workspace + build-dir notifications to running server
```
