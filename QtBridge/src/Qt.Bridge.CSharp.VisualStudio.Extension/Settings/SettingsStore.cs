// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell.Settings;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Settings
{
    internal sealed class SettingsStore : IWhatsNewState
    {
        private const string RootCollectionPath = "QtBridge";
        private const string WhatsNewCollectionPath = RootCollectionPath + "\\WhatsNew";
        private const string LastSeenVersionProperty = "LastSeenVersion";
        private const string LastOpenedVersionProperty = "LastOpenedVersion";
        private const string LoggingCollectionPath = RootCollectionPath + "\\Logging";
        private const string LogVerbosityProperty = "Verbosity";

        private readonly WritableSettingsStore store;

        public SettingsStore(IServiceProvider serviceProvider)
        {
            var manager = new ShellSettingsManager(serviceProvider);
            store = manager.GetWritableSettingsStore(SettingsScope.UserSettings);
        }

        public string? LastSeenVersion
        {
            get
            {
                EnsureWhatsNewCollection();
                return store.PropertyExists(WhatsNewCollectionPath, LastSeenVersionProperty)
                    ? store.GetString(WhatsNewCollectionPath, LastSeenVersionProperty)
                    : null;
            }
            set
            {
                EnsureWhatsNewCollection();
                store.SetString(WhatsNewCollectionPath, LastSeenVersionProperty, value ?? "");
            }
        }

        public string? LastOpenedVersion
        {
            get
            {
                EnsureWhatsNewCollection();
                return store.PropertyExists(WhatsNewCollectionPath, LastOpenedVersionProperty)
                    ? store.GetString(WhatsNewCollectionPath, LastOpenedVersionProperty)
                    : null;
            }
            set
            {
                EnsureWhatsNewCollection();
                store.SetString(WhatsNewCollectionPath, LastOpenedVersionProperty, value ?? "");
            }
        }

        public string? LogVerbosity
        {
            get => store.PropertyExists(LoggingCollectionPath, LogVerbosityProperty)
                ? store.GetString(LoggingCollectionPath, LogVerbosityProperty)
                : null;
            set
            {
                if (!store.CollectionExists(LoggingCollectionPath))
                    store.CreateCollection(LoggingCollectionPath);
                store.SetString(LoggingCollectionPath, LogVerbosityProperty, value ?? "");
            }
        }

        public void Reset()
        {
            if (store.CollectionExists(RootCollectionPath))
                store.DeleteCollection(RootCollectionPath);
        }

        private void EnsureWhatsNewCollection()
        {
            if (!store.CollectionExists(WhatsNewCollectionPath))
                store.CreateCollection(WhatsNewCollectionPath);
        }
    }
}
