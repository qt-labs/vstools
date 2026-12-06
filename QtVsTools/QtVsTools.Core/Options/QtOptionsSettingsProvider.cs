// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace QtVsTools.Core.Options
{
    /// <summary>
    /// The service through which the Visual Studio settings (2026 and later) read and write the
    /// general options of Qt VS Tools.
    /// </summary>
    [Guid(QtOptionsSettingsProvider.ServiceGuidString)]
    public interface IQtOptionsSettingsService : ICachingExternalSettingsProvider
    { }

    /// <summary>
    /// Provides the settings of <see cref="QtOptionsPage"/> and the QTMSBUILD environment
    /// variable.
    /// </summary>
    public sealed class QtOptionsSettingsProvider : RegistrySettingsProvider<QtOptionsPage>,
        IQtOptionsSettingsService
    {
        public const string ServiceGuidString = "DED3932B-DB05-4249-9118-73E129788C41";

        public const string QtMsBuildPathMoniker = "qtMsBuildPath";

        private const string QtMsBuildVariable = "QTMSBUILD";

        public QtOptionsSettingsProvider()
            : base(() => QtOptionsPageSettings.Instance)
        { }

        /// <summary> All monikers this provider handles. </summary>
        public static IEnumerable<string> Monikers =>
            Settings.Keys.Concat(new[] { QtMsBuildPathMoniker });

        protected override bool TryReadOther(string moniker, out object value)
        {
            if (moniker == QtMsBuildPathMoniker) {
                value = Environment.GetEnvironmentVariable(QtMsBuildVariable) ?? "";
                return true;
            }
            value = null;
            return false;
        }

        protected override bool TryValidateOther(string moniker, object value, out string error)
        {
            error = null;
            return moniker == QtMsBuildPathMoniker && value is string;
        }

        protected override void CommitOther(string moniker, object value)
        {
            if (moniker == QtMsBuildPathMoniker)
                SetQtMsBuildPath(value as string);
        }

        /// <summary>
        /// Opens the folder of the log files: the button of the Output Pane region, the only
        /// region of this service with one.
        /// </summary>
        public override Task OpenBackingStoreAsync(CancellationToken cancellationToken)
        {
            try {
                var folder = Qt.VisualStudio.Shared.LogFile.DefaultDirectory;
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })
                    ?.Dispose();
            } catch (Exception exception) {
                exception.Log();
            }
            return Task.CompletedTask;
        }

        private static void SetQtMsBuildPath(string path)
        {
            if (string.IsNullOrEmpty(path)
                || path == Environment.GetEnvironmentVariable(QtMsBuildVariable)) {
                return;
            }
            Environment.SetEnvironmentVariable(QtMsBuildVariable, path,
                EnvironmentVariableTarget.User);
            Environment.SetEnvironmentVariable(QtMsBuildVariable, path,
                EnvironmentVariableTarget.Process);
        }
    }
}
