// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary>
    /// What tells the notifications of one extension apart from those of another in the
    /// Visual Studio Notifications tool window.
    /// </summary>
    internal sealed class NotificationIdentity
    {
        public const int InvokeActionCommandId = 0x0100;

        /// <param name="productName">The name the tool window shows as the source.</param>
        /// <param name="providerId">
        /// The GUID of the service that the extension registers for its notification provider;
        /// Visual Studio stores it with durable notifications, so it must not change.
        /// </param>
        /// <param name="commandSet">
        /// The command group through which the tool window invokes the actions of durable
        /// notifications.
        /// </param>
        public NotificationIdentity(string productName, Guid providerId, Guid commandSet)
        {
            ProductName = productName;
            ProviderId = providerId;
            CommandSet = commandSet;
        }

        public string ProductName { get; }
        public Guid ProviderId { get; }
        public Guid CommandSet { get; }
    }
}
