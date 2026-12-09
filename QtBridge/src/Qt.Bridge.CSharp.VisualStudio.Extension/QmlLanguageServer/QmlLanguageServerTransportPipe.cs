// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.Diagnostics;
using System.IO;
using System.IO.Pipelines;
using System.Runtime.Serialization.Json;
using System.Text;
using Qt.Bridge.CSharp.VisualStudio.Extension.Diagnostics;
using Qt.Bridge.CSharp.VisualStudio.Extension.QmlLanguageServer.Contracts;
using Qt.Bridge.CSharp.VisualStudio.Extension.Settings.QmlLanguageServer;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.QmlLanguageServer
{
    /// <summary>
    /// Wraps the QML Language Server process as an LSP transport pipe. Relays bytes between the
    /// VS LSP host and the process stdin/stdout. Accepts out-of-band notification injections via
    /// <see cref="EnqueueNotification"/>; notifications are held until after the LSP
    /// <c>initialized</c> handshake and then delivered without waiting for VS to send a message.
    /// </summary>
    internal sealed partial class QmlLanguageServerTransportPipe : IDuplexPipe, IDisposable
    {
        private readonly Process process;
        private readonly IExtensionLog log;
        private readonly Pipe vsReadPipe;
        private readonly Pipe vsWritePipe;
        private readonly CancellationTokenSource cts;
        private readonly InjectedMessageQueue injectedMessages = new();
        private readonly Task relayFromTask;
        private readonly Task relayToTask;

        public QmlLanguageServerTransportPipe(
            Process proc,
            IExtensionLog extensionLog,
            QmlLanguageServerOptions options)
        {
            process = proc;
            log = extensionLog;
            Options = options;
            cts = new CancellationTokenSource();
            vsReadPipe = new Pipe();
            vsWritePipe = new Pipe();

            Input = vsReadPipe.Reader;
            Output = vsWritePipe.Writer;

            InitializeLogging(options.Logging);

            process.EnableRaisingEvents = true;
            process.Exited += OnProcessExited;
            process.ErrorDataReceived += OnErrorDataReceived;
            process.BeginErrorReadLine();

            relayFromTask = RelayFromProcessAsync(
                options.SemanticTokenDeltasEnabled ? null : new SemanticTokenCapabilitiesFilter(),
                cts.Token);
            relayToTask = RelayToProcessAsync(cts.Token);
        }

        public PipeReader Input { get; }
        public PipeWriter Output { get; }

        /// <summary>
        /// The settings this qmlls session was started with.
        /// </summary>
        public QmlLanguageServerOptions Options { get; }

        /// <summary>
        /// Completes once the VS -> process relay has stopped, i.e. VS closed its end of the
        /// connection or the process exited. Never faults.
        /// </summary>
        public Task Closed => relayToTask;

        /// <summary> Completes once VS sent <c>initialized</c> for this session. </summary>
        public Task Initialized => injectedMessages.ServerInitialized;

        /// <summary>
        /// Enqueues <paramref name="json"/> (a raw JSON notification body) for delivery to the QML
        /// Language Server. Framing is applied automatically. The notification is sent only after
        /// the LSP <c>initialized</c> handshake has completed.
        /// </summary>
        public void EnqueueNotification(string json)
        {
            var framed = Encoding.UTF8.GetBytes(FrameLspMessage(json));
            TraceLspTraffic("EXT -> QML LS (queued)", framed);
            injectedMessages.EnqueueNotification(framed);
        }

        public void Dispose()
        {
            process.Exited -= OnProcessExited;
            process.ErrorDataReceived -= OnErrorDataReceived;
            cts.Cancel();

            injectedMessages.Complete();

            try {
                // Use JoinableTaskFactory.Run so VS main-thread pumping continues while we
                // wait, avoiding the deadlock risk of a raw Task.Wait() on a VS-managed thread.
#pragma warning disable VSTHRD003
                _ = Microsoft.VisualStudio.Shell.ThreadHelper.JoinableTaskFactory.Run(
                    () => Task.WhenAny(
                        Task.WhenAll(relayFromTask, relayToTask),
                        Task.Delay(TimeSpan.FromMilliseconds(500))));
#pragma warning restore VSTHRD003
            } catch (Exception) {}

            try {
                if (!process.HasExited)
                    process.Kill();
            } catch (Exception) {}

            process.Dispose();
            cts.Dispose();
        }

        /// <summary>
        /// Builds the JSON body for a <c>workspace/didChangeWorkspaceFolders</c> notification.
        /// <paramref name="folderUri"/> must be a file URI. Pass <paramref name="add"/>
        /// <see langword="true"/> to register, <see langword="false"/> to unregister.
        /// </summary>
        internal static string BuildWorkspaceFolderNotification(string folderUri, bool add)
        {
            var folder = new WorkspaceFolderDto {
                Uri = folderUri,
                Name = GetFolderName(folderUri)
            };
            var dto = new WorkspaceFoldersNotificationDto {
                Params = new WorkspaceFoldersEventContainerDto {
                    Event = new WorkspaceFoldersEventDto {
                        Added = add ? [folder] : [],
                        Removed = add ? [] : [folder]
                    }
                }
            };
            using var ms = new MemoryStream();
            new DataContractJsonSerializer(typeof(WorkspaceFoldersNotificationDto))
                .WriteObject(ms, dto);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        /// <summary>
        /// Builds the JSON body for a <c>$/addBuildDirs</c> notification.
        /// <paramref name="folderUri"/> must be a file URI identifying the project source root;
        /// <paramref name="buildDirs"/> are filesystem paths passed directly to qmlls.
        /// </summary>
        internal static string BuildAddBuildDirsNotification(
            string folderUri,
            IEnumerable<string> buildDirs)
        {
            var dto = new AddBuildDirsNotificationDto {
                Params = new AddBuildDirsParamsDto {
                    BuildDirsToSet = [
                        new BuildDirsEntryDto {
                            BaseUri = folderUri,
                            BuildDirs = [..buildDirs]
                        }
                    ]
                }
            };
            using var ms = new MemoryStream();
            new DataContractJsonSerializer(typeof(AddBuildDirsNotificationDto))
                .WriteObject(ms, dto);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        internal static string FrameLspMessage(string body) =>
            $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";

        private static string GetFolderName(string folderUri)
        {
            try {
                var localPath = new Uri(folderUri).LocalPath.TrimEnd('/', '\\');
                var name = Path.GetFileName(localPath);
                return string.IsNullOrEmpty(name) ? folderUri : name;
            } catch {
                return folderUri;
            }
        }

        private void OnProcessExited(object? sender, EventArgs e)
        {
            log.Info("QML Language Server: process exited.");

            // Signal the relay tasks to stop. They will complete the pipe ends
            // as part of their own cleanup, keeping completion single-ownership.
            try {
                cts.Cancel();
            } catch (ObjectDisposedException) {
                // Dispose() beat us here - nothing to do.
            }
        }

        private void OnErrorDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.Data))
                log.Info($"QML Language Server (stderr): {e.Data}");
        }

        private async Task RelayFromProcessAsync(
            SemanticTokenCapabilitiesFilter? capabilitiesFilter,
            CancellationToken ct)
        {
            log.Info("QML Language Server transport: process -> VS relay started.");

            Exception? fault = null;
            var logBuffer = lspLogEnabled ? new LspByteBuffer() : null;
            try {
                var source = process.StandardOutput.BaseStream;
                var writer = vsReadPipe.Writer;
                var buffer = new byte[4096];
                while (!ct.IsCancellationRequested) {
                    var read = await source.ReadAsync(buffer, 0, buffer.Length, ct);
                    if (read == 0)
                        break;
                    var forward = capabilitiesFilter == null || capabilitiesFilter.IsPassThrough
                        ? buffer.AsMemory(0, read)
                        : capabilitiesFilter.Filter(buffer.AsSpan(0, read));
                    if (forward.IsEmpty)
                        continue;
                    var mem = writer.GetMemory(forward.Length);
                    forward.CopyTo(mem);
                    writer.Advance(forward.Length);
                    var result = await writer.FlushAsync(ct);
                    if (result.IsCompleted)
                        break;

                    if (logBuffer == null)
                        continue;

                    // Parse incoming messages for optional LSP file logging only.
                    logBuffer.Append(forward.Span);
                    while (logBuffer.TryExtractMessage(out var msg)) {
                        var method = LspByteBuffer.TryExtractMethod(msg);
                        TraceLspTraffic("QML LS -> VS", msg, method);
                    }
                }
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                fault = ex;
            }

            await vsReadPipe.Writer.CompleteAsync(fault);

            if (fault != null)
                log.Error("QML Language Server transport: process -> VS relay faulted.", fault);
            else
                log.Info("QML Language Server transport: process -> VS relay completed.");
        }

        private async Task RelayToProcessAsync(CancellationToken ct)
        {
            log.Info("QML Language Server transport: VS -> process relay started.");

            Exception? fault = null;
            var msgBuffer = new LspByteBuffer();
            var documentSync = new DocumentSyncFilter();
            try {
                var reader = vsWritePipe.Reader;
                var dest = process.StandardInput.BaseStream;
                while (!ct.IsCancellationRequested) {
                    var vsReadTask = reader.ReadAsync(ct).AsTask();

                    // After initialized: drain pending notifications immediately without waiting
                    // for VS to send a message (project switches produce no VS LSP traffic).
                    if (injectedMessages.IsServerInitialized) {
                        while (!vsReadTask.IsCompleted) {
                            var task = injectedMessages
                                .WaitToReadNotificationsAsync(ct).AsTask();
                            if (await Task.WhenAny(vsReadTask, task) == vsReadTask)
                                break;
                            while (injectedMessages.TryReadNotification(out var pending)) {
                                TraceLspTraffic("EXT -> QML LS (written)", pending);
                                await dest.WriteAsync(pending, 0, pending.Length, ct);
                            }
                            await dest.FlushAsync(ct);
                        }
                    }

                    var result = await vsReadTask;
                    var sequence = result.Buffer;
                    foreach (var segment in sequence)
                        msgBuffer.Append(segment.Span);
                    reader.AdvanceTo(sequence.End);

                    while (msgBuffer.TryExtractMessage(out var message)) {
                        var method = LspByteBuffer.TryExtractMethod(message);
                        if (documentSync.TryHoldBack(method, message, out var uri)) {
                            TraceLspTraffic("VS -> QML LS (held back)", message, method);
                            log.Verbose($"QML Language Server transport: held back {method} "
                                + $"for {uri}, the document is still open.");
                            continue;
                        }
                        TraceLspTraffic("VS -> QML LS", message, method);

                        await dest.WriteAsync(message, 0, message.Length, ct);

                        if (!injectedMessages.IsServerInitialized
                            && string.Equals(method, "initialized", StringComparison.Ordinal)) {
                            injectedMessages.MarkServerInitialized();
                            // Drain anything enqueued before initialized arrived.
                            while (injectedMessages.TryReadNotification(out var pending)) {
                                TraceLspTraffic("EXT -> QML LS (written)", pending);
                                await dest.WriteAsync(pending, 0, pending.Length, ct);
                            }
                        }

                        await dest.FlushAsync(ct);
                    }

                    if (result.IsCompleted)
                        break;
                }
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                fault = ex;
            }

            await vsWritePipe.Reader.CompleteAsync(fault);

            if (fault != null)
                log.Error("QML Language Server transport: VS -> process relay faulted.", fault);
            else
                log.Info("QML Language Server transport: VS -> process relay completed.");
        }

    }
}
