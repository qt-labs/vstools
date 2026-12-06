// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.ComponentModel;
using Microsoft.VisualStudio.Shell;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Settings.Logging
{
    /// <summary> The log verbosity on the Visual Studio 2022 options page. </summary>
    public sealed class LoggingOptionsPage : DialogPage
    {
        public enum Level { Off, Normal, Verbose }

        [Category("Output and logs")]
        [DisplayName("Log verbosity")]
        [Description("How much Qt Bridge for C# writes to its output pane and to its log files in "
            + @"%LOCALAPPDATA%\QtProject\VisualStudio\Logs. Normal leaves out the details that "
            + "only help to analyze a problem.")]
        [DefaultValue(Level.Verbose)]
        public Level Verbosity { get; set; } = Level.Verbose;

        public override void LoadSettingsFromStorage()
        {
            Verbosity = (Level)Enum.Parse(typeof(Level),
                BridgeLogSettings.Read(ServiceProvider.GlobalProvider));
        }

        public override void SaveSettingsToStorage() =>
            BridgeLogSettings.Write(ServiceProvider.GlobalProvider, Verbosity.ToString());
    }
}
