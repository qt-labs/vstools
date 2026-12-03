// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using static System.Environment.SpecialFolder;

namespace Qt.Bridge.CSharp.VisualStudio.Core
{
    /// <summary>
    /// The per-user data of the Qt Bridge extension, under
    /// <c>%LOCALAPPDATA%\QtProject\VisualStudio\QtBridge</c>, next to the data and logs of the
    /// other Qt extensions.
    /// </summary>
    public static class QtBridgeUserDataPaths
    {
        private const string OrganizationDirectoryName = "QtProject";
        private const string VisualStudioDirectoryName = "VisualStudio";
        private const string ProductDirectoryName = "QtBridge";
        private const string NotificationsDirectoryName = "Notifications";
        private const string WhatsNewDirectoryName = "WhatsNew";

        private const string LocalAppDataEnvironmentVariable = "%LocalAppData%";

        public static string RootDirectory =>
            Path.Combine(Environment.GetFolderPath(LocalApplicationData),
                OrganizationDirectoryName, VisualStudioDirectoryName, ProductDirectoryName);

        public static string RootDirectoryDisplayPath =>
            Path.Combine(LocalAppDataEnvironmentVariable,
                OrganizationDirectoryName, VisualStudioDirectoryName, ProductDirectoryName);

        public static string NotificationsDirectory =>
            Path.Combine(RootDirectory, NotificationsDirectoryName);

        public static string NotificationsDirectoryDisplayPath =>
            Path.Combine(RootDirectoryDisplayPath, NotificationsDirectoryName);

        public static string WhatsNewDirectory =>
            Path.Combine(RootDirectory, WhatsNewDirectoryName);
    }
}
