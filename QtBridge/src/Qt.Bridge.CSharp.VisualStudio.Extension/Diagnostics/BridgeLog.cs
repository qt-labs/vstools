// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.Diagnostics;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Documents;

#pragma warning disable VSEXTPREVIEW_OUTPUTWINDOW

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Diagnostics
{
    /// <summary>
    /// Creates the logs of the Qt Bridge extension. All of them write to one log file per
    /// process; those with extensibility access also to the Qt Bridge output channel.
    /// </summary>
    internal static class BridgeLog
    {
        private static readonly LogFile File = new("qtbridge");

        private static readonly Lazy<IExtensionLog> Default = new(() => CreateLog(null, null));

        /// <summary>
        /// Creates a log; without arguments, returns the shared log without output channel.
        /// </summary>
        public static IExtensionLog Create(VisualStudioExtensibility? extensibility = null,
            TraceSource? trace = null)
        {
            return extensibility == null && trace == null
                ? Default.Value
                : CreateLog(extensibility, trace);
        }

        private static IExtensionLog CreateLog(VisualStudioExtensibility? extensibility,
            TraceSource? trace)
        {
            trace ??= new TraceSource("QtBridge");
            trace.Switch.Level = SourceLevels.Verbose;
            return new ExtensionLog(File,
                extensibility == null ? null : new OutputChannelPane(extensibility, trace),
                trace);
        }

        private sealed class OutputChannelPane(VisualStudioExtensibility extensibility,
            TraceSource trace) : ILogPane
        {
            private readonly object channelLock = new();
            private Task<OutputChannel?>? channelTask;

            public void WriteLine(string line)
            {
                _ = WriteLineAsync(line);
            }

            private async Task WriteLineAsync(string line)
            {
                try {
                    var channel = await GetOrCreateChannelAsync();
                    if (channel != null)
                        await channel.WriteLineAsync($"[Qt Bridge] {line}");
                } catch (Exception ex) when (ex is not OperationCanceledException) {
                    trace.TraceEvent(TraceEventType.Warning, 0,
                        $"Qt Bridge: failed to write to output pane: {ex.Message}");
                }
            }

            private Task<OutputChannel?> GetOrCreateChannelAsync()
            {
                lock (channelLock) {
                    return channelTask ??= CreateChannelAsync();
                }
            }

            private async Task<OutputChannel?> CreateChannelAsync()
            {
                try {
                    return await extensibility.Views().Output
                        .CreateOutputChannelAsync("Qt Bridge for C#", CancellationToken.None);
                } catch (Exception ex) when (ex is not OperationCanceledException) {
                    trace.TraceEvent(TraceEventType.Warning, 0,
                        $"Qt Bridge: failed to create output channel: {ex.Message}");
                    return null;
                }
            }
        }
    }
}

#pragma warning restore VSEXTPREVIEW_OUTPUTWINDOW
