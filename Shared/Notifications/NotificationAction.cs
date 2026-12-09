// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary> How an InfoBar shows an action. </summary>
    internal enum InfoBarActionStyle
    {
        Button,
        Link
    }

    /// <summary>
    /// The text of an action and the callback it runs. For durable tool window notifications,
    /// <see cref="ActionId"/> identifies the action across Visual Studio sessions.
    /// </summary>
    internal sealed class NotificationAction
    {
        /// <param name="closesInfoBar">
        /// Whether an InfoBar closes once the action has run.
        /// </param>
        public NotificationAction(string text, Func<CancellationToken, Task> executeAsync,
            string? actionId = null, InfoBarActionStyle style = InfoBarActionStyle.Button,
            bool closesInfoBar = true)
        {
            Text = text;
            ExecuteAsync = executeAsync;
            ActionId = actionId;
            Style = style;
            ClosesInfoBar = closesInfoBar;
        }

        public string Text { get; }
        public Func<CancellationToken, Task> ExecuteAsync { get; }
        public string? ActionId { get; }
        public InfoBarActionStyle Style { get; }
        public bool ClosesInfoBar { get; }
    }
}
