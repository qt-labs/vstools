// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.Runtime.InteropServices;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Notifications
{
    /// <summary>
    /// The notification provider service of Qt Bridge for the Notifications tool window; its
    /// GUID is the provider id, which Visual Studio stores with durable notifications.
    /// </summary>
    [Guid(ProviderGuidString)]
    public sealed class BridgeNotificationProvider
    {
        public const string ProviderGuidString = "A7A4D9F1-5F2E-4E4C-9A15-3B0A9D7E6C21";

        internal static NotificationIdentity Identity { get; } = new(
            "Qt Bridge for C#",
            new Guid(ProviderGuidString),
            new Guid("28F7F04D-06C3-47CE-9793-CC13E9BA0D5E"));
    }
}
