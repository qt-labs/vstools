// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.IO;

namespace Qt.VisualStudio.Shared
{
    /// <summary>
    /// The per-user data of the Qt extensions, under
    /// <c>%LOCALAPPDATA%\QtProject\VisualStudio</c>: the logs of all of them and a directory
    /// per extension that needs one.
    /// </summary>
    internal static class QtUserDataPaths
    {
        private const string LocalAppDataDisplayName = "%LOCALAPPDATA%";
        private const string OrganizationDirectoryName = "QtProject";
        private const string VisualStudioDirectoryName = "VisualStudio";
        private const string LogsDirectoryName = "Logs";

        public static string RootDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            OrganizationDirectoryName, VisualStudioDirectoryName);

        /// <summary> <see cref="RootDirectory"/> as shown to users. </summary>
        public static string RootDirectoryDisplayPath => Path.Combine(LocalAppDataDisplayName,
            OrganizationDirectoryName, VisualStudioDirectoryName);

        public static string LogsDirectory => Path.Combine(RootDirectory, LogsDirectoryName);
    }
}
