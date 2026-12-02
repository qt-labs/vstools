// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;

namespace Qt.VisualStudio.Shared
{
    internal interface IExtensionLog
    {
        void Verbose(string message);
        void Info(string message);
        void Warning(string message);
        void Error(string message, Exception? exception = null);
    }

    /// <summary>
    /// Receives the lines of an <see cref="ExtensionLog"/> for an output pane.
    /// </summary>
    internal interface ILogPane
    {
        void WriteLine(string line);
    }

    internal enum LogVerbosity
    {
        Off,
        Normal,
        Verbose
    }
}
