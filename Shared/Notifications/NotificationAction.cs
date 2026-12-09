// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary>
    /// The text of an action and the callback it runs. For durable tool window notifications,
    /// <see cref="ActionId"/> identifies the action across Visual Studio sessions.
    /// </summary>
    internal sealed class NotificationAction
    {
        public NotificationAction(string text, Func<CancellationToken, Task> executeAsync,
            string? actionId = null)
        {
            Text = text;
            ExecuteAsync = executeAsync;
            ActionId = actionId;
        }

        public string Text { get; }
        public Func<CancellationToken, Task> ExecuteAsync { get; }
        public string? ActionId { get; }
    }
}
