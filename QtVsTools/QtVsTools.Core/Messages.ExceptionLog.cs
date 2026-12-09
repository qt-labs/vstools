// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using Qt.VisualStudio.Shared;

using static System.Environment;

namespace QtVsTools.Core
{
    using Options;

    /// <summary> Exception logging helpers for the Messages class. </summary>
    public static partial class Messages
    {
        /// <summary> The log file of Qt VS Tools; the output pane stays with Messages. </summary>
        internal static readonly ExtensionLog FileLog = new(new LogFile("qtvstools"));

        /// <summary>
        /// Applies the log verbosity option; the log of Qt VS Tools reads it on every entry.
        /// </summary>
        public static void ApplyLogVerbosity()
        {
            ExtensionLog.Verbosity = QtOptionsPage.LogVerbosity switch
            {
                QtOptionsPage.LogVerbosityLevel.Off => LogVerbosity.Off,
                QtOptionsPage.LogVerbosityLevel.Normal => LogVerbosity.Normal,
                _ => LogVerbosity.Verbose
            };
        }

        /// <summary> Log exception details to file and optionally to the output pane. </summary>
        public static void Log(this Exception exception, bool clear = false, bool activate = false)
        {
            FileLog.Error($"An exception ({exception.GetType().Name}) occurred.", exception);

            if (!QtOptionsPage.ShowExceptionsInOutputPane)
                return;

            var text = ExceptionToString(exception);
            MsgQueue.Enqueue(new Msg
            {
                Clear = clear,
                Text = text,
                Activate = activate
            });
            FlushMessages();
        }

        /// <summary> Format exception details for the output pane. </summary>
        private static string ExceptionToString(Exception exception)
        {
            return $"An exception ({exception.GetType().Name}) occurred.{NewLine}"
                + $"Message:{NewLine}   {exception.Message}{NewLine}"
                + $"Stack Trace:{NewLine}   {exception.StackTrace?.Trim()}{NewLine}{NewLine}";
        }
    }
}
