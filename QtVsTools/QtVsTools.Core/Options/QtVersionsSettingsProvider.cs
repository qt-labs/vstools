// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace QtVsTools.Core.Options
{
    /// <summary>
    /// The service of the Qt Versions region; a service of its own because its button detects
    /// Qt installations, and a button cannot tell which region of a service it belongs to.
    /// </summary>
    [Guid(QtVersionsSettingsProvider.ServiceGuidString)]
    public interface IQtVersionsSettingsService : ICachingExternalSettingsProvider
    { }

    /// <summary>
    /// Provides the Qt versions; its buttons add the Qt installations that the Qt maintenance
    /// tool and Qt Creator know, and set the default version, and store the result at once.
    /// </summary>
    public sealed class QtVersionsSettingsProvider : QtOptionsSettingsProvider,
        IQtVersionsSettingsService, IExternalArrayItemCommandsProvider
    {
        public new const string ServiceGuidString = "A1C8403D-5697-45B1-9FF9-0C31F29B3C56";

        private readonly JoinableTaskFactory joinableTaskFactory;

        /// <param name="joinableTaskFactory">
        /// The factory of the package, which joins the work of the commands when it unloads.
        /// </param>
        public QtVersionsSettingsProvider(JoinableTaskFactory joinableTaskFactory)
        {
            this.joinableTaskFactory = joinableTaskFactory;
        }

        public override async Task OpenBackingStoreAsync(CancellationToken cancellationToken)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            try {
                var qmakePaths = QtVersionsTable.FindQMakePaths();
                // Runs qmake or qtpaths for each installation.
                await TaskScheduler.Default;
                var found = QtVersionsTable.GetCompatibleVersions(qmakePaths);
                if (!TryGetQtVersions(GetCurrentValue(QtVersionsMoniker), out var versions,
                    out var defaultIndex)) {
                    return;
                }
                if (AddDetectedVersions(versions, found) == 0)
                    return;
                if (defaultIndex < 0)
                    defaultIndex = 0;
                await StoreValueAsync(QtVersionsMoniker, ToContent(versions, defaultIndex),
                    cancellationToken);
            } catch (Exception exception) {
                exception.Log();
            }
        }

        public Task<IReadOnlyList<IArrayItemCommand>> GetArrayItemCommandsAsync(
            string arraySettingMoniker, CancellationToken cancellationToken)
        {
            IReadOnlyList<IArrayItemCommand> commands = arraySettingMoniker == QtVersionsMoniker
                ? new IArrayItemCommand[] { new SetDefaultCommand(this) }
                : Array.Empty<IArrayItemCommand>();
            return Task.FromResult(commands);
        }

        /// <summary> Makes a row the default version. </summary>
        private sealed class SetDefaultCommand : IArrayItemCommand
        {
            private readonly QtVersionsSettingsProvider provider;

            public SetDefaultCommand(QtVersionsSettingsProvider provider)
            {
                this.provider = provider;
            }

            public string Title => "Set as default";
            public string Description => "Use this Qt version for projects that do not "
                + "select one.";
            public int DefaultActionPriority => 0;

            public Task<bool> IsEnabledAsync(IDictionary<string, object> arrayItemContent,
                CancellationToken cancellationToken)
            {
                var isDefault = arrayItemContent.TryGetValue(IsDefaultProperty, out var value)
                    && value is true;
                var isWindows = !arrayItemContent.TryGetValue(HostProperty, out var host)
                    || host as string == nameof(BuildHost.Windows);
                return Task.FromResult(!isDefault && isWindows);
            }

            public void Invoke(IDictionary<string, object> arrayItemContent)
            {
                var name = arrayItemContent.TryGetValue(NameProperty, out var value)
                    ? value as string : null;
                // Not awaited: the page shows the result once the store is saved.
                provider.joinableTaskFactory.RunAsync(async () =>
                {
                    try {
                        await provider.SetDefaultAsync(name);
                    } catch (Exception exception) {
                        exception.Log();
                    }
                }).Task.Forget();
            }
        }

        private async Task SetDefaultAsync(string name)
        {
            name = QtVersionManager.SanitizeVersionName(name);
            if (string.IsNullOrEmpty(name)
                || !TryGetQtVersions(GetCurrentValue(QtVersionsMoniker), out var versions, out _)) {
                return;
            }
            var index = versions.FindIndex(version => version.Name == name);
            if (index >= 0) {
                await StoreValueAsync(QtVersionsMoniker, ToContent(versions, index),
                    CancellationToken.None);
            }
        }

        /// <summary>
        /// Adds the detected versions whose folder and name are not in the list yet; returns
        /// how many it added.
        /// </summary>
        public static int AddDetectedVersions(List<QtVersionEntry> versions,
            IEnumerable<(string Name, string Path)> detected)
        {
            var added = 0;
            foreach (var (name, path) in detected) {
                var known = versions.Any(version => version.Host == BuildHost.Windows
                    && string.Equals(NormalizeQtPath(version.Path), path,
                        StringComparison.OrdinalIgnoreCase));
                if (known || versions.Any(version => string.Equals(version.Name, name,
                    StringComparison.OrdinalIgnoreCase))) {
                    continue;
                }
                versions.Add(new QtVersionEntry { Name = name, Path = path });
                ++added;
            }
            return added;
        }
    }
}
