// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;
using Newtonsoft.Json.Linq;

namespace QtVsTools.Test.Core
{
    using QtVsTools.Core.Common;
    using QtVsTools.Core.Options;
    using TestAdapter;

    using static QtVsTools.Core.Options.QtOptionsSettingsProvider;
    using static QtVsTools.Core.Options.RegistrySettingsProvider<
        QtVsTools.Core.Options.QtOptionsPage>;

    [TestClass]
    public class Test_QtOptionsSettingsProvider
    {
        private static Dictionary<string, JObject> RegisteredSettings(params string[] serviceIds)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "QtVsTools.registration.json");
            var registration = JObject.Parse(File.ReadAllText(path));
            return registration["properties"]!
                .Children<JProperty>()
                .Where(region => serviceIds.Contains(
                    (string)region.Value["callback"]?["serviceId"]))
                .SelectMany(region => region.Value["properties"]!.Children<JProperty>())
                .ToDictionary(setting => setting.Name, setting => (JObject)setting.Value);
        }

        private static void AssertMatches(IReadOnlyDictionary<string, PropertyInfo> settings,
            Dictionary<string, JObject> registered)
        {
            foreach (var setting in settings) {
                var json = registered[setting.Key];
                var type = setting.Value.PropertyType;
                var expectedType = type == typeof(bool) ? "boolean"
                    : type == typeof(int) || type == typeof(QtOptionsPage.Timeout) ? "integer"
                    : "string";
                Assert.AreEqual(expectedType, (string)json["type"], setting.Key);

                var defaultValue = ToExternal(
                    setting.Value.GetCustomAttribute<SettingsAttribute>().DefaultValue, type);
                Assert.AreEqual(defaultValue, json["default"]!.ToObject(defaultValue.GetType()),
                    setting.Key);

                if (type.IsEnum && type != typeof(QtOptionsPage.Timeout)) {
                    Assert.AreSequenceEqual(Enum.GetNames(type),
                        json["enum"]!.Values<string>().ToArray(), setting.Key);
                }
            }
        }

        [TestMethod]
        public void Test_RegistrationListsEveryOption()
        {
            // The Qt versions have a service of their own, served by a subclass.
            Assert.AreSequenceEqual(Monikers.ToList(),
                RegisteredSettings(ServiceGuidString, QtVersionsSettingsProvider.ServiceGuidString)
                    .Keys.ToList(), SequenceOrder.InAnyOrder);
            Assert.AreSequenceEqual(QtTestPageSettingsProvider.Monikers.ToList(),
                RegisteredSettings(QtTestPageSettingsProvider.ServiceGuidString).Keys.ToList(),
                SequenceOrder.InAnyOrder);
        }

        [TestMethod]
        public void Test_RegistrationMatchesTypesAndDefaults()
        {
            AssertMatches(Settings, RegisteredSettings(ServiceGuidString));
            AssertMatches(QtTestPageSettingsProvider.Settings,
                RegisteredSettings(QtTestPageSettingsProvider.ServiceGuidString));
        }

        [TestMethod]
        public void Test_ConvertFromExternal()
        {
            var timeout = Settings["qmlDebuggerTimeout"];
            Assert.IsTrue(TryConvertFromExternal(5000L, timeout, out var converted));
            Assert.AreEqual((QtOptionsPage.Timeout)5000, converted);
            Assert.IsFalse(TryConvertFromExternal(-1, timeout, out _));

            var theme = Settings["colorTheme"];
            Assert.IsTrue(TryConvertFromExternal("Dark", theme, out converted));
            Assert.AreEqual(QtOptionsPage.EditorColorTheme.Dark, converted);
            Assert.IsFalse(TryConvertFromExternal("Blue", theme, out _));

            Assert.IsTrue(TryConvertFromExternal(3L, Settings["searchDevReleaseTimeout"],
                out converted));
            Assert.AreEqual(3, converted);
            Assert.IsFalse(TryConvertFromExternal("yes", Settings["telemetryEnable"], out _));

            // A string setting without default goes back to null when emptied.
            var fileName = QtTestPageSettingsProvider.Settings["fileName"];
            Assert.IsTrue(TryConvertFromExternal("", fileName, out converted));
            Assert.IsNull(converted);
            Assert.IsTrue(TryConvertFromExternal("", Settings["stylesheetPath"], out converted));
            Assert.AreEqual("", converted);
        }

        [TestMethod]
        public void Test_ValidateTestOutputFileName()
        {
            var provider = new QtTestPageSettingsProvider();
            Assert.IsNull(provider.ValidateValue("fileName", null));
            Assert.IsNull(provider.ValidateValue("fileName", @"C:\Temp\out.xml"));
            Assert.IsNotNull(provider.ValidateValue("fileName", @"C:\Temp\a,b.xml"));
            Assert.IsNotNull(provider.ValidateValue("fileName", "out.xml"));
            Assert.IsNotNull(provider.ValidateValue("fileName", "-"));
            Assert.IsNull(provider.ValidateValue("level", "v1"));
        }

        [TestMethod]
        public void Test_AddDetectedVersions()
        {
            var versions = new List<QtVersionEntry>
            {
                new() { Name = "mine", Path = @"C:\Qt\6.8.0\msvc2022_64\bin" }
            };
            var added = QtVersionsSettingsProvider.AddDetectedVersions(versions, new[]
            {
                ("6.8.0_msvc2022_64", @"C:\Qt\6.8.0\msvc2022_64"),
                ("MINE", @"C:\Qt\6.9.0\msvc2022_64"),
                ("6.9.0_msvc2022_arm64", @"C:\Qt\6.9.0\msvc2022_arm64")
            });
            Assert.AreEqual(1, added);
            Assert.HasCount(2, versions);
            Assert.AreEqual("6.9.0_msvc2022_arm64", versions[1].Name);
        }

        [TestMethod]
        public void Test_QtVersionRows()
        {
            var rows = new List<IReadOnlyDictionary<string, object>>
            {
                new Dictionary<string, object>
                {
                    [NameProperty] = "6.8", [PathProperty] = @"C:\Qt\6.8.0\msvc2022_64"
                },
                new Dictionary<string, object>
                {
                    [NameProperty] = "wsl", [PathProperty] = "/opt/qt", [HostProperty] = "LinuxWSL"
                }
            };
            Assert.IsTrue(TryGetQtVersions(new ArraySettingContent(rows, 1), out var versions,
                out var defaultIndex));
            Assert.AreEqual(1, defaultIndex);
            Assert.AreEqual("6.8", versions[0].Name);
            Assert.AreEqual(@"C:\Qt\6.8.0\msvc2022_64", versions[0].InstallDir);
            Assert.AreEqual("WSL:/opt/qt:", versions[1].InstallDir);

            // The default follows the isDefault column when the index is missing.
            var content = ToContent(versions, 1);
            Assert.AreEqual(true, content.Items![1][IsDefaultProperty]);
            Assert.AreEqual(false, content.Items[0][IsDefaultProperty]);
            Assert.IsTrue(TryGetQtVersions(content.Items, out _, out defaultIndex));
            Assert.AreEqual(1, defaultIndex);

            var linux = QtVersionEntry.FromInstallDir("ssh", "SSH:/opt/qt:clang++");
            Assert.AreEqual(BuildHost.LinuxSSH, linux.Host);
            Assert.AreEqual("/opt/qt", linux.Path);
            Assert.AreEqual("clang++", linux.Compiler);

            var invalid = new List<QtVersionEntry>
            {
                new() { Name = "a", Path = "/x", Host = BuildHost.LinuxSSH },
                new() { Name = "A", Path = "/y", Host = BuildHost.LinuxSSH },
                new() { Name = "", Path = "/z", Host = BuildHost.LinuxWSL },
                new() { Name = "b", Path = @"C:\does\not\exist" },
                // Stored as entered, so what would need changes is rejected.
                new() { Name = " c", Path = @"C:\Qt" },
                new() { Name = "d", Path = @"C:\Qt\6.8.0\msvc2022_64\bin" },
                new() { Name = "e", Path = @"C:\Qt\..\Qt" },
                new() { Name = "f", Path = @"C:\Qt " }
            };
            var errors = ValidateQtVersions(invalid).ToList();
            Assert.HasCount(7, errors);
            Assert.IsTrue(errors.Any(error => error.StartsWith("a - ")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("b - The folder")));
            Assert.IsTrue(errors.Any(error => error.StartsWith(" c - The name")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("d - Select the Qt installation")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("e - Use the full path")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("f - The path must not")));
        }

        [TestMethod]
        public void Test_RejectReservedNamesColonsAndRemoteDefault()
        {
            var versions = new List<QtVersionEntry>
            {
                new() { Name = "$(DefaultQtVersion)", Path = "/x", Host = BuildHost.LinuxSSH },
                new() { Name = "$(qtdir)", Path = "/y", Host = BuildHost.LinuxWSL },
                new() { Name = "path", Path = "/opt/qt:6.8", Host = BuildHost.LinuxSSH },
                new() { Name = "compiler", Path = "/opt/qt", Host = BuildHost.LinuxSSH,
                    Compiler = "g++:13" },
                new() { Name = "remote", Path = "/opt/qt", Host = BuildHost.LinuxWSL }
            };
            var errors = ValidateQtVersions(versions, defaultIndex: 4).ToList();
            Assert.HasCount(5, errors);
            Assert.IsTrue(errors.Any(error => error == "$(DefaultQtVersion) - The name is reserved"));
            Assert.IsTrue(errors.Any(error => error == "$(qtdir) - The name is reserved"));
            Assert.IsTrue(errors.Any(error => error.StartsWith("path - Path and compiler")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("compiler - Path and compiler")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("remote - The default")));
        }

        [TestMethod]
        public void Test_SameQtVersionsInAnyOrder()
        {
            // As the settings page stores them: a new row at the end, its own column order.
            IReadOnlyList<IDictionary<string, object>> page = new List<IDictionary<string, object>>
            {
                new Dictionary<string, object>
                {
                    [IsDefaultProperty] = true, [NameProperty] = "b", [PathProperty] = "/qt/b",
                    [HostProperty] = "LinuxSSH", [CompilerProperty] = "g++"
                },
                new Dictionary<string, object>
                {
                    [IsDefaultProperty] = false, [NameProperty] = "a", [PathProperty] = "/qt/a",
                    [HostProperty] = "LinuxWSL", [CompilerProperty] = "g++"
                }
            };
            // As the registry returns them: sorted by name.
            var stored = new[]
            {
                new QtVersionEntry { Name = "a", Path = "/qt/a", Host = BuildHost.LinuxWSL,
                    Compiler = "g++" },
                new QtVersionEntry { Name = "b", Path = "/qt/b", Host = BuildHost.LinuxSSH,
                    Compiler = "g++" }
            };
            Assert.IsTrue(HaveSameQtVersions(page, ToContent(stored, 1)));
            Assert.IsFalse(HaveSameQtVersions(page, ToContent(stored, 0)),
                "The default differs.");

            stored[0].Path = "/qt/other";
            Assert.IsFalse(HaveSameQtVersions(page, ToContent(stored, 1)), "A path differs.");
        }

        [TestMethod]
        public void Test_ValidateQtMsBuildPath()
        {
            var folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(folder);
            try {
                Assert.IsNotNull(QtMsBuildEnvironment.Validate(folder), "No qt.targets.");
                File.WriteAllText(Path.Combine(folder, "qt.targets"), "<Project />");
                Assert.IsNull(QtMsBuildEnvironment.Validate(folder));

                Assert.IsNotNull(QtMsBuildEnvironment.Validate(""));
                Assert.IsNotNull(QtMsBuildEnvironment.Validate("QtMsBuild"));
                Assert.IsNotNull(QtMsBuildEnvironment.Validate(Path.Combine(folder, "missing")));
            } finally {
                Directory.Delete(folder, true);
            }
        }

        private sealed class MemorySettings : SettingsBase<QtOptionsPage>
        {
            public readonly Dictionary<string, object> Registry;

            public MemorySettings(Dictionary<string, object> registry)
            {
                Registry = registry;
                Initialize();
            }

            public override void SaveSettings()
            {
                foreach (var pair in Settings)
                    Registry[pair.Key] = pair.Value is bool flag ? flag ? 1 : 0 : pair.Value;
                OnChanged();
            }

            protected override Dictionary<string, object> LoadSettings() => new(Registry);
        }

        [TestMethod]
        public void Test_ReloadPicksUpChangesFromOtherInstances()
        {
            var level = typeof(QtOptionsPage).GetProperty(nameof(QtOptionsPage.HelpPreference));
            var debugger = typeof(QtOptionsPage)
                .GetProperty(nameof(QtOptionsPage.QmlDebuggerEnabled));
            var levelKey = level!.GetCustomAttribute<SettingsAttribute>()!.Key;
            var debuggerKey = debugger!.GetCustomAttribute<SettingsAttribute>()!.Key;
            var settings = new MemorySettings(new Dictionary<string, object>
            {
                [levelKey] = "Online", [debuggerKey] = 0
            });
            var changes = 0;
            settings.Changed += (_, _) => ++changes;

            // Values set and saved in their property types match what the registry holds.
            settings.SetValue(debugger, true);
            settings.SetValue(level, QtOptionsPage.SourcePreference.Offline);
            settings.SaveSettings();
            changes = 0;
            settings.Reload();
            Assert.AreEqual(0, changes);

            settings.Registry[levelKey] = "Online";
            settings.Reload();
            Assert.AreEqual(1, changes);
            Assert.AreEqual(QtOptionsPage.SourcePreference.Online, settings.GetValue(level));
        }
    }
}
