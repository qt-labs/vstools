// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Settings.Logging
{
    /// <summary>
    /// The log verbosity of Qt Bridge, kept in the Visual Studio settings store so that
    /// the Visual Studio 2022 options page and the Visual Studio 2026 settings share it.
    /// </summary>
    internal static class BridgeLogSettings
    {
        public const string Off = "Off";
        public const string Normal = "Normal";
        public const string Verbose = "Verbose";

        public static IReadOnlyList<string> Levels { get; } = [Off, Normal, Verbose];

        /// <summary> Raised after <see cref="Write"/> stored a new verbosity. </summary>
        public static event Action? Changed;

        public static string Read(IServiceProvider serviceProvider)
        {
            var stored = new SettingsStore(serviceProvider).LogVerbosity;
            return stored != null && Levels.Contains(stored) ? stored : Verbose;
        }

        public static void Write(IServiceProvider serviceProvider, string level)
        {
            new SettingsStore(serviceProvider).LogVerbosity = level;
            Apply(level);
            Changed?.Invoke();
        }

        /// <summary> Makes the log of Qt Bridge use the verbosity from now on. </summary>
        public static void Apply(string level)
        {
            ExtensionLog.Verbosity = level switch
            {
                Off => LogVerbosity.Off,
                Normal => LogVerbosity.Normal,
                _ => LogVerbosity.Verbose
            };
        }
    }
}
