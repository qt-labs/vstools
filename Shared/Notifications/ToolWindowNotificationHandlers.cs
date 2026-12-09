// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary>
    /// The callbacks of a transient tool window notification. Visual Studio supplies the click
    /// label, so there is no text.
    /// </summary>
    internal sealed class ToolWindowNotificationHandlers
    {
        public ToolWindowNotificationHandlers(
            Func<CancellationToken, Task>? onClick = null,
            Func<CancellationToken, Task>? onDismiss = null,
            Func<CancellationToken, Task>? onExpire = null)
        {
            OnClick = onClick;
            OnDismiss = onDismiss;
            OnExpire = onExpire;
        }

        public Func<CancellationToken, Task>? OnClick { get; }
        public Func<CancellationToken, Task>? OnDismiss { get; }
        public Func<CancellationToken, Task>? OnExpire { get; }
    }
}
