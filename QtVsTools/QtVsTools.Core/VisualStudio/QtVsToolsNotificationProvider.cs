// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Qt.VisualStudio.Shared.Notifications;

namespace QtVsTools.VisualStudio
{
    using Core;

    /// <summary>
    /// The notification provider service of Qt VS Tools for the Visual Studio Notifications
    /// tool window; its GUID is the provider id, which Visual Studio stores with durable
    /// notifications.
    /// </summary>
    /// <remarks>
    /// The package registers this type with ProvideService, calls <see cref="Initialize"/> and
    /// <see cref="RegisterCommandTargetAsync"/> when it loads and <see cref="Shutdown"/> when it
    /// is disposed.
    /// </remarks>
    [Guid(ProviderGuidString)]
    public sealed class QtVsToolsNotificationProvider
    {
        public const string ProviderGuidString = "E37A7C6B-CEC3-4217-888B-1A44B83D21AD";

        private static readonly NotificationIdentity Identity = new(
            "Qt Visual Studio Tools",
            new Guid(ProviderGuidString),
            new Guid("952BF2F4-320E-47B7-A4CC-69EA416CCA05"));

        private static ToolWindowNotificationHost host;

        private QtVsToolsNotificationProvider()
        { }

        /// <summary> The tool window notifications, or <c>null</c> before initialization. </summary>
        internal static IToolWindowNotificationService Notifications => host?.Notifications;

        /// <summary>
        /// Prepares the tool window notifications; registers the durable actions, so that
        /// notifications from earlier sessions work.
        /// </summary>
        public static void Initialize(AsyncPackage package)
        {
            if (host != null)
                return;
            host = new ToolWindowNotificationHost(package, Identity, Messages.FileLog);
            foreach (var action in Core.Notifications.DurableActions)
                host.Notifications.RegisterDurableAction(action);
        }

        /// <summary> The object to return from the service callback of the package. </summary>
        public static object CreateService() => host?.CreateProviderService();

        public static Task RegisterCommandTargetAsync(CancellationToken ct) =>
            host?.RegisterCommandTargetAsync(ct) ?? Task.CompletedTask;

        public static void Shutdown()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            host?.Dispose();
            host = null;
        }
    }
}
