// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.IO;
using Microsoft.VisualStudio.Shell;
using Qt.Bridge.CSharp.VisualStudio.Core;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.WhatsNew
{
    /// <summary> What's New of Qt Bridge. </summary>
    internal static class BridgeWhatsNew
    {
        // Stored by Visual Studio with durable notifications: keep them.
        private const string ActionIdPrefix = "qtbridge.whatsNew";
        private static readonly Guid ReminderNotificationId =
            new("f89787a6-f4c9-43e9-9b83-1e34fd528008");

        public static WhatsNewIdentity CreateIdentity()
        {
            var pageActions = new Dictionary<string, Action>
            {
                ["create-project"] = () =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    if (Package.GetGlobalService(typeof(EnvDTE.DTE)) is EnvDTE.DTE dte)
                        dte.ExecuteCommand("File.NewProject");
                },
                ["open-settings"] = VisualStudioVersion.OpenSettings
            };

            return new WhatsNewIdentity(
                productName: "Qt Bridge for C#",
                currentVersion: ExtensionVersionInfo.GetInstalledVersion(),
                pageTemplatePath: Path.Combine(ExtensionAssemblyInfo.GetLocation(), "Resources",
                    "WhatsNew", "whatsnew.html"),
                dataDirectory: QtBridgeUserDataPaths.WhatsNewDirectory,
                actionIdPrefix: ActionIdPrefix,
                reminderNotificationId: ReminderNotificationId,
                pageActionScheme: "qtbridge",
                pageActions: pageActions,
                fallback: new WhatsNewFallback(
                    url: "https://www.qt.io/blog/tag/qt-bridges",
                    actionId: ActionIdPrefix + ".openBlog",
                    actionLabel: "Qt Bridges Blog",
                    name: "the Qt Bridges blog"));
        }
    }
}
