// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace QtVsTools.Test.QtMsBuild.Build
{
    /// <summary>
    /// Target platform for the test builds. Follows the architecture of the Qt version the
    /// test projects resolve (QT_ARCH in mkspecs/qconfig.pri), so that the build links against
    /// matching Qt libraries; falls back to the native host architecture. The test projects are
    /// authored for x64 and are retargeted on the fly when cloned into a temp directory.
    /// </summary>
    public static class TestPlatform
    {
        private const string AuthoredPlatform = "x64";

        private static readonly Lazy<string> LazyName = new(Detect);

        public static string Name => LazyName.Value;

        public static string Arg => $"-p:Platform={Name}";

        // The platform in configurations ('Debug|x64') and in <Platform>x64</Platform>, but not in
        // paths such as ...\Hostx64\x64\...
        private static readonly Regex AuthoredPlatformRegex = new(
            $@"(?<=\|){AuthoredPlatform}\b|(?<=<Platform>){AuthoredPlatform}(?=</Platform>)");

        public static string Retarget(string text)
        {
            if (text is null || Name == AuthoredPlatform)
                return text;
            return AuthoredPlatformRegex.Replace(text, Name);
        }

        public static bool IsProjectFile(string path)
        {
            var ext = Path.GetExtension(path);
            return new[] { ".vcxproj", ".sln", ".filters", ".props" }
                .Contains(ext, StringComparer.OrdinalIgnoreCase);
        }

        private static string Detect()
        {
            return FromQtArch(QtArch()) ?? HostPlatform();
        }

        private static string FromQtArch(string qtArch)
        {
            return qtArch?.ToLowerInvariant() switch
            {
                "x86_64" => "x64",
                "arm64" => "ARM64",
                "i386" => "Win32",
                _ => null
            };
        }

        private static string QtArch()
        {
            try {
                using var temp = new TempProject();
                temp.Clone(TempProject.QtProjectV304, retarget: false);
                // QtInstallDir does not depend on the platform; evaluate as authored.
                var qtDir = MsBuild.GetProperty(temp.ProjectDir, temp.ProjectPath,
                    "QtInstallDir", $"-p:Platform={AuthoredPlatform}", "-p:Configuration=Debug");
                var qconfig = Path.Combine(qtDir, "mkspecs", "qconfig.pri");
                if (!File.Exists(qconfig))
                    return null;
                return File.ReadLines(qconfig)
                    .Select(line => Regex.Match(line, @"^\s*QT_ARCH\s*=\s*(\S+)"))
                    .Where(match => match.Success)
                    .Select(match => match.Groups[1].Value)
                    .FirstOrDefault();
            } catch (Exception exception) {
                // Building for the host instead of the Qt architecture fails only when linking.
                Console.WriteLine($"TestPlatform: cannot read QT_ARCH, building for the host "
                    + $"architecture: {exception.Message}");
                return null;
            }
        }

        private static string HostPlatform()
        {
            const ushort imageFileMachineArm64 = 0xAA64;
            try {
                // Unlike RuntimeInformation, this sees through x64 emulation on ARM64.
                if (IsWow64Process2(GetCurrentProcess(), out _, out var nativeMachine))
                    return nativeMachine == imageFileMachineArm64 ? "ARM64" : "x64";
            } catch (EntryPointNotFoundException) {
            }
            return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "ARM64" : "x64";
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsWow64Process2(IntPtr process,
            out ushort processMachine, out ushort nativeMachine);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
    }
}
