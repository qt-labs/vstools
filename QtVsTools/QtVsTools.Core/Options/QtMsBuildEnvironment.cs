// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.IO;

namespace QtVsTools.Core.Options
{
    /// <summary>
    /// The Qt/MSBuild path of the options pages: the QTMSBUILD environment variable.
    /// </summary>
    /// <remarks>
    /// The pages show the variable of the user, which new processes inherit. Visual Studio
    /// itself runs with the value of the process that started it, and the package replaces a
    /// value without Qt/MSBuild files by the standard location at startup.
    /// </remarks>
    public static class QtMsBuildEnvironment
    {
        public const string Variable = "QTMSBUILD";

        public static string Path =>
            Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.User)
            ?? Environment.GetEnvironmentVariable(Variable)
            ?? "";

        /// <summary>
        /// Why <paramref name="path"/> cannot be used, or <c>null</c> if it can.
        /// </summary>
        public static string Validate(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return "Select the folder with the Qt/MSBuild files.";
            try {
                if (!System.IO.Path.IsPathRooted(path))
                    return "Use the full path of the folder with the Qt/MSBuild files.";
                if (!File.Exists(System.IO.Path.Combine(path, "qt.targets")))
                    return "The folder does not contain the Qt/MSBuild files (qt.targets).";
            } catch (ArgumentException) {
                return "The path contains invalid characters.";
            }
            return null;
        }

        /// <summary> Sets the variable for the user and for this process. </summary>
        /// <remarks> Waits until all windows have handled the change. </remarks>
        public static void Set(string path)
        {
            if (path == Path && path == Environment.GetEnvironmentVariable(Variable))
                return;
            Environment.SetEnvironmentVariable(Variable, path, EnvironmentVariableTarget.User);
            Environment.SetEnvironmentVariable(Variable, path, EnvironmentVariableTarget.Process);
        }
    }
}
