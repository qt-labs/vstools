// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Diagnostics;

namespace Qt.VisualStudio.Shared
{
    /// <summary>
    /// Writes the diagnostics of an extension to a trace source, a log file and, from Info on,
    /// an output pane.
    /// </summary>
    internal sealed class ExtensionLog : IExtensionLog
    {
        private readonly LogFile file;
        private readonly ILogPane? pane;
        private readonly TraceSource? trace;

        public ExtensionLog(LogFile file, ILogPane? pane = null, TraceSource? trace = null)
        {
            this.file = file ?? throw new ArgumentNullException(nameof(file));
            this.pane = pane;
            this.trace = trace;
        }

        /// <summary>
        /// The verbosity of all logs of the extension, which sets it from its log verbosity
        /// setting. Off writes nothing to the file and the pane; Normal leaves out Verbose.
        /// </summary>
        public static LogVerbosity Verbosity { get; set; } = LogVerbosity.Verbose;

        public void Verbose(string message) => Write(TraceEventType.Verbose, "Verbose", message);

        public void Info(string message) => Write(TraceEventType.Information, "Info", message);

        public void Warning(string message) => Write(TraceEventType.Warning, "Warning", message);

        public void Error(string message, Exception? exception = null)
        {
            Write(TraceEventType.Error, "Error",
                exception == null ? message : $"{message}{Environment.NewLine}{exception}");
        }

        private void Write(TraceEventType type, string level, string message)
        {
            trace?.TraceEvent(type, 0, message);
            var verbosity = Verbosity;
            if (verbosity == LogVerbosity.Off)
                return;
            if (type == TraceEventType.Verbose && verbosity != LogVerbosity.Verbose)
                return;
            file.Write(level, message);
            if (type != TraceEventType.Verbose)
                pane?.WriteLine($"[{level}] {message}");
        }
    }
}
