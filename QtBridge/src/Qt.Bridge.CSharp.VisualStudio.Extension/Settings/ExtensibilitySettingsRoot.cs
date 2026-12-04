// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Settings;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Settings
{
    internal static class ExtensibilitySettingsRoot
    {
        /// <summary> The node "Qt" that every Qt extension defines with the same title, so
        /// that it exists with any of them installed. </summary>
        [VisualStudioContribution]
        internal static SettingCategory QtRootCategory { get; } = new("qt",
            "%QtBridge.Settings.Qt.DisplayName%");

        [VisualStudioContribution]
        internal static SettingCategory RootCategory { get; } = new("bridge",
            "%QtBridge.Settings.Root.DisplayName%", QtRootCategory);
    }
}
