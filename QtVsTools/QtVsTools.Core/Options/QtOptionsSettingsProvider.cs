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
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace QtVsTools.Core.Options
{
    using static Common.Utils;

    /// <summary>
    /// The service through which the Visual Studio settings (2026 and later) read and write the
    /// general options and the Qt versions of Qt VS Tools.
    /// </summary>
    [Guid(QtOptionsSettingsProvider.ServiceGuidString)]
    public interface IQtOptionsSettingsService : ICachingExternalSettingsProvider
    { }

    /// <summary>
    /// Provides the settings of <see cref="QtOptionsPage"/>, the QTMSBUILD environment variable
    /// and the Qt versions, which <see cref="QtVersionManager"/> keeps in the registry.
    /// </summary>
    public class QtOptionsSettingsProvider : RegistrySettingsProvider<QtOptionsPage>,
        IQtOptionsSettingsService
    {
        public const string ServiceGuidString = "DED3932B-DB05-4249-9118-73E129788C41";

        public const string QtMsBuildPathMoniker = "qtMsBuildPath";
        public const string QtVersionsMoniker = "qtVersions";

        public const string NameProperty = "name";
        public const string PathProperty = "path";
        public const string HostProperty = "host";
        public const string CompilerProperty = "compiler";
        public const string IsDefaultProperty = "isDefault";

        private const string QtMsBuildVariable = "QTMSBUILD";
        private const string DefaultLinuxCompiler = "g++";

        // The Qt versions in the form the settings page last stored them; see TryReadOther.
        private ArraySettingContent storedQtVersions;

        public QtOptionsSettingsProvider()
            : base(() => QtOptionsPageSettings.Instance)
        { }

        /// <summary> All monikers this provider handles. </summary>
        public static IEnumerable<string> Monikers =>
            Settings.Keys.Concat(new[] { QtMsBuildPathMoniker, QtVersionsMoniker });

        protected override bool TryReadOther(string moniker, out object value)
        {
            switch (moniker) {
            case QtMsBuildPathMoniker:
                value = Environment.GetEnvironmentVariable(QtMsBuildVariable) ?? "";
                return true;
            case QtVersionsMoniker:
                // The settings page compares the rows, in order and with the order of their
                // columns, with what it stored, and reports any difference as a change in the
                // backing store. The registry keeps neither order.
                var stored = ReadQtVersions();
                value = storedQtVersions is { } last && HaveSameQtVersions(last, stored)
                    ? last : stored;
                return true;
            default:
                value = null;
                return false;
            }
        }

        protected override bool TryValidateOther(string moniker, object value, out string error)
        {
            error = null;
            switch (moniker) {
            case QtMsBuildPathMoniker:
                return value is string;
            case QtVersionsMoniker:
                if (!TryGetQtVersions(value, out var versions, out var defaultIndex)) {
                    error = "Invalid list of Qt versions.";
                    return false;
                }
                var errors = ValidateQtVersions(versions, defaultIndex).ToList();
                if (errors.Count == 0)
                    return true;
                error = string.Join(Environment.NewLine, errors);
                return false;
            default:
                return false;
            }
        }

        protected override void CommitOther(string moniker, object value)
        {
            switch (moniker) {
            case QtMsBuildPathMoniker:
                SetQtMsBuildPath(value as string);
                break;
            case QtVersionsMoniker:
                if (!TryGetQtVersions(value, out var versions, out var defaultIndex))
                    break;
                SaveQtVersions(versions, defaultIndex);
                storedQtVersions = CopyQtVersions(value);
                break;
            }
        }

        /// <summary>
        /// Whether two lists hold the same Qt versions and the same default, in any order.
        /// </summary>
        public static bool HaveSameQtVersions(object first, object second)
        {
            if (!TryGetQtVersions(first, out var firstVersions, out var firstDefault)
                || !TryGetQtVersions(second, out var secondVersions, out var secondDefault)
                || firstVersions.Count != secondVersions.Count) {
                return false;
            }
            string DefaultName(List<QtVersionEntry> versions, int index) =>
                index >= 0 && index < versions.Count ? versions[index].Name : null;
            if (DefaultName(firstVersions, firstDefault)
                != DefaultName(secondVersions, secondDefault)) {
                return false;
            }
            IEnumerable<string> Keys(IEnumerable<QtVersionEntry> versions) => versions
                .Select(version => $"{version.Name}|{version.InstallDir}|{version.Compiler}")
                .OrderBy(key => key, StringComparer.Ordinal);
            return Keys(firstVersions).SequenceEqual(Keys(secondVersions));
        }

        /// <summary>
        /// A copy of the rows that keeps the order of the rows and of their columns.
        /// </summary>
        private static ArraySettingContent CopyQtVersions(object value)
        {
            IEnumerable<IEnumerable<KeyValuePair<string, object>>> rows = value switch
            {
                ArraySettingContent content => content.Items
                    ?? Array.Empty<IReadOnlyDictionary<string, object>>(),
                IEnumerable<IReadOnlyDictionary<string, object>> readOnlyRows => readOnlyRows,
                IEnumerable<IDictionary<string, object>> dictionaryRows => dictionaryRows,
                _ => Array.Empty<IReadOnlyDictionary<string, object>>()
            };
            var copy = rows
                .Select(row => (IReadOnlyDictionary<string, object>)row
                    .ToDictionary(pair => pair.Key, pair => pair.Value))
                .ToList();
            return new ArraySettingContent(copy,
                value is ArraySettingContent { UserSelectedDefaultItemIndex: var index }
                    ? index : -1);
        }

        protected override async Task OnCommittedAsync(IReadOnlyList<string> monikers,
            CancellationToken cancellationToken)
        {
            if (!monikers.Contains(QtVersionsMoniker))
                return;

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            if (Notifications.NoQtVersion.IsOpen && QtVersionManager.GetVersions().Any())
                Notifications.NoQtVersion.Close();
            if (Instances.CMake.ActiveProject is { } project)
                await project.CheckQtStatusAsync();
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

        protected override bool TryConvertResult<T>(object value, out T result)
        {
            result = default;
            if (value is not ArraySettingContent content)
                return false;
            var items = content.Items ?? Array.Empty<IReadOnlyDictionary<string, object>>();
            if (items is T readOnlyItems) {
                result = readOnlyItems;
                return true;
            }
            IReadOnlyList<IDictionary<string, object>> dictionaries = items
                .Select(item => (IDictionary<string, object>)item.ToDictionary(
                    pair => pair.Key, pair => pair.Value))
                .ToList();
            if (dictionaries is not T dictionaryItems)
                return false;
            result = dictionaryItems;
            return true;
        }

        /// <summary> A Qt version as one row of the settings table. </summary>
        public sealed class QtVersionEntry
        {
            public string Name { get; set; } = "";
            public string Path { get; set; } = "";
            public BuildHost Host { get; set; } = BuildHost.Windows;
            public string Compiler { get; set; } = "msvc";

            /// <summary> The registry form: a Windows path, or "SSH|WSL:path:compiler". </summary>
            public string InstallDir
            {
                get
                {
                    if (Host == BuildHost.Windows)
                        return Path;
                    var access = Host == BuildHost.LinuxSSH ? "SSH" : "WSL";
                    var compiler = Compiler == DefaultLinuxCompiler ? "" : Compiler;
                    return $"{access}:{Path}:{compiler}";
                }
            }

            public static QtVersionEntry FromInstallDir(string name, string installDir)
            {
                var entry = new QtVersionEntry { Name = name, Path = installDir };
                if (!installDir.StartsWith("SSH:") && !installDir.StartsWith("WSL:"))
                    return entry;

                var parts = installDir.Split(':');
                entry.Host = parts[0] == "SSH" ? BuildHost.LinuxSSH : BuildHost.LinuxWSL;
                entry.Path = parts[1];
                entry.Compiler = parts.Length > 2 && !string.IsNullOrEmpty(parts[2])
                    ? parts[2] : DefaultLinuxCompiler;
                return entry;
            }
        }

        /// <summary>
        /// A table row; the read-only isDefault column shows the default version, which the
        /// table does not mark itself.
        /// </summary>
        public static IReadOnlyDictionary<string, object> ToRow(QtVersionEntry entry,
            bool isDefault) =>
            new Dictionary<string, object>
            {
                [NameProperty] = entry.Name,
                [PathProperty] = entry.Path,
                [HostProperty] = entry.Host.ToString(),
                [CompilerProperty] = entry.Compiler,
                [IsDefaultProperty] = isDefault
            };

        public static ArraySettingContent ToContent(IReadOnlyList<QtVersionEntry> versions,
            int defaultIndex) =>
            new(versions.Select((version, index) => ToRow(version, index == defaultIndex))
                .ToList(), defaultIndex);

        public static bool TryGetQtVersions(object value, out List<QtVersionEntry> versions,
            out int defaultIndex)
        {
            IEnumerable<IReadOnlyDictionary<string, object>> rows;
            defaultIndex = -1;
            switch (value) {
            case ArraySettingContent content:
                rows = content.Items ?? Array.Empty<IReadOnlyDictionary<string, object>>();
                defaultIndex = content.UserSelectedDefaultItemIndex;
                break;
            case IEnumerable<IReadOnlyDictionary<string, object>> readOnlyRows:
                rows = readOnlyRows;
                break;
            case IEnumerable<IDictionary<string, object>> dictionaryRows:
                rows = dictionaryRows.Select(row => (IReadOnlyDictionary<string, object>)
                    new Dictionary<string, object>(row));
                break;
            default:
                versions = null;
                return false;
            }

            versions = new List<QtVersionEntry>();
            var rowDefault = -1;
            foreach (var row in rows) {
                if (row.TryGetValue(IsDefaultProperty, out var isDefault)
                    && isDefault is true) {
                    rowDefault = versions.Count;
                }
                var host = BuildHost.Windows;
                if (row.TryGetValue(HostProperty, out var hostValue)
                    && !Enum.TryParse(hostValue as string, out host)) {
                    return false;
                }
                var compiler = GetString(row, CompilerProperty).Trim();
                if (compiler.Length == 0)
                    compiler = host == BuildHost.Windows ? "msvc" : DefaultLinuxCompiler;
                versions.Add(new QtVersionEntry
                {
                    Name = GetString(row, NameProperty),
                    Path = GetString(row, PathProperty),
                    Host = host,
                    Compiler = compiler
                });
            }
            // The table may hand back the rows without the default index.
            if (defaultIndex < 0)
                defaultIndex = rowDefault;
            return true;
        }

        /// <summary>
        /// Messages for the versions that cannot be saved. Versions are stored as entered, since
        /// the settings page reports a conflict if the stored form differs; names and paths that
        /// would need changes are rejected instead.
        /// </summary>
        public static IEnumerable<string> ValidateQtVersions(IReadOnlyList<QtVersionEntry> versions,
            int defaultIndex = -1)
        {
            // Projects of all hosts fall back to the default, which must be a Windows path.
            if (defaultIndex >= 0 && defaultIndex < versions.Count
                && versions[defaultIndex].Host != BuildHost.Windows) {
                yield return $"{versions[defaultIndex].Name} - The default Qt version must be "
                    + "on the Windows host";
            }

            var duplicates = versions
                .GroupBy(version => version.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1 && !string.IsNullOrEmpty(group.Key))
                .Select(group => $"{group.Key} - The name is used more than once");
            foreach (var duplicate in duplicates)
                yield return duplicate;

            foreach (var version in versions) {
                if (string.IsNullOrWhiteSpace(version.Name)) {
                    yield return "A Qt version needs a name";
                    continue;
                }
                if (version.Name != QtVersionManager.SanitizeVersionName(version.Name)) {
                    yield return $"{version.Name} - The name must not contain backslashes or "
                        + "start or end with spaces";
                    continue;
                }
                if (version.Name.ToUpperInvariant() is "$(QTDIR)" or "$(DEFAULTQTVERSION)") {
                    yield return $"{version.Name} - The name is reserved";
                    continue;
                }
                if (string.IsNullOrWhiteSpace(version.Path)) {
                    yield return $"{version.Name} - The path is empty";
                    continue;
                }
                if (version.Path != version.Path.Trim()) {
                    yield return $"{version.Name} - The path must not start or end with spaces";
                    continue;
                }
                if (version.Host != BuildHost.Windows) {
                    // The colon separates host, path and compiler in the stored form.
                    if (version.Path.Contains(':') || version.Compiler.Contains(':'))
                        yield return $"{version.Name} - Path and compiler must not contain colons";
                    continue;
                }

                var path = version.Path;
                if (NormalizeQtPath(path) != path) {
                    yield return $"{version.Name} - Select the Qt installation folder, the one "
                        + "that contains the bin folder";
                    continue;
                }
                if (!IsFullPath(path)) {
                    yield return $"{version.Name} - Use the full path, for example "
                        + @"C:\Qt\6.8.0\msvc2022_64";
                    continue;
                }
                if (!Directory.Exists(path)) {
                    yield return $"{version.Name} - The folder does not exist";
                    continue;
                }
                var versionInfo = VersionInformation.GetOrAddByPath(path);
                if (versionInfo == null) {
                    yield return $"{version.Name} - Could not read Qt version information";
                    continue;
                }
                var generator = versionInfo.GetQMakeConfEntry("MAKEFILE_GENERATOR");
                if (generator is "MSVC.NET" or "MSBUILD")
                    continue;
                yield return string.IsNullOrEmpty(generator)
                    ? $"{version.Name} - Could not detect makefile generator"
                    : $"{version.Name} - Incompatible makefile generator: {generator}";
            }
        }

        /// <summary>
        /// The Qt installation folder for a path to it, its bin folder or qmake.exe.
        /// </summary>
        public static string NormalizeQtPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;
            if (string.Equals(Path.GetFileName(path), "qmake.exe", IgnoreCase))
                path = Path.GetDirectoryName(path);
            if (string.Equals(Path.GetFileName(path ?? ""), "bin", IgnoreCase))
                path = Path.GetDirectoryName(path);
            return path;
        }

        /// <summary>
        /// Whether a path is stored unchanged: QtVersionManager stores the full path of the
        /// folder.
        /// </summary>
        private static bool IsFullPath(string path)
        {
            try {
                return Path.IsPathRooted(path)
                    && string.Equals(new DirectoryInfo(path).FullName, path,
                        StringComparison.Ordinal);
            } catch (Exception exception) when (exception is ArgumentException
                or NotSupportedException or PathTooLongException) {
                return false;
            }
        }

        private static ArraySettingContent ReadQtVersions()
        {
            var defaultName = QtVersionManager.GetDefaultVersionName();
            var entries = QtVersionManager.GetVersions()
                .Select(name => (Name: name, InstallDir: QtVersionManager.GetInstallPath(name)))
                .Where(version => !string.IsNullOrEmpty(version.InstallDir))
                .Select(version => QtVersionEntry.FromInstallDir(version.Name, version.InstallDir))
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return ToContent(entries, entries.FindIndex(entry => entry.Name == defaultName));
        }

        private static void SaveQtVersions(IReadOnlyList<QtVersionEntry> versions, int defaultIndex)
        {
            var names = new HashSet<string>(versions.Select(version => version.Name),
                StringComparer.OrdinalIgnoreCase);
            var removed = QtVersionManager.GetVersions().Where(name => !names.Contains(name));
            foreach (var name in removed.ToList())
                QtVersionManager.RemoveVersion(name);

            foreach (var version in versions) {
                QtVersionManager.SaveVersion(version.Name, version.InstallDir,
                    checkPath: version.Host == BuildHost.Windows);
            }

            // The page shows no default, so a stale name must not mark a version added later.
            if (defaultIndex >= 0 && defaultIndex < versions.Count)
                QtVersionManager.SaveDefaultVersion(versions[defaultIndex].Name);
            else
                QtVersionManager.RemoveDefaultVersion();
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

        private static string GetString(IReadOnlyDictionary<string, object> row, string key) =>
            row.TryGetValue(key, out var value) ? value as string ?? "" : "";
    }
}
