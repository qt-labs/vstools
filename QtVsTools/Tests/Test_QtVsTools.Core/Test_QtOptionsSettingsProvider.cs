// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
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
            Assert.AreSequenceEqual(Monikers.ToList(),
                RegisteredSettings(ServiceGuidString).Keys.ToList(), SequenceOrder.InAnyOrder);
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
