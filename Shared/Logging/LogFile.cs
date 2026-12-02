// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Qt.VisualStudio.Shared
{
    /// <summary>
    /// Appends log lines to one file per process, so that diagnostics survive without a debugger.
    /// </summary>
    /// <remarks>
    /// The directory is <c>%QT_VS_LOG_DIR%</c> or
    /// <c>%LOCALAPPDATA%\QtProject\VisualStudio\Logs</c>, shared by all Qt extensions.
    /// Writing never throws: a log that cannot be written is dropped.
    /// </remarks>
    internal sealed class LogFile : IDisposable
    {
        /// <summary>
        /// Size after which the log continues in a new file, so that a long session cannot grow
        /// one file without limit.
        /// </summary>
        public const long DefaultMaximumFileSize = 4 * 1024 * 1024;

        /// <summary>
        /// Size of all files of a prefix; opening a file deletes the oldest ones beyond it.
        /// </summary>
        public const long DefaultMaximumTotalSize = 20 * 1024 * 1024;

        private readonly object writeLock = new();
        private readonly string prefix;
        private readonly string directory;
        private readonly long maximumFileSize;
        private readonly long maximumTotalSize;
        private StreamWriter? writer;
        private string? sessionStamp;
        private int part;
        private bool failed;

        public LogFile(string prefix, string? directory = null,
            long maximumFileSize = DefaultMaximumFileSize,
            long maximumTotalSize = DefaultMaximumTotalSize)
        {
            this.prefix = prefix ?? throw new ArgumentNullException(nameof(prefix));
            this.directory = directory ?? DefaultDirectory;
            this.maximumFileSize = maximumFileSize;
            this.maximumTotalSize = maximumTotalSize;
        }

        public static string DefaultDirectory
        {
            get {
                var configured = Environment.GetEnvironmentVariable("QT_VS_LOG_DIR");
                return !string.IsNullOrWhiteSpace(configured)
                    ? configured!
                    : Path.Combine(Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),
                        "QtProject", "VisualStudio", "Logs");
            }
        }

        /// <summary>
        /// The current file of this process, or <c>null</c> before the first line.
        /// </summary>
        public string? FilePath { get; private set; }

        public void Write(string level, string message)
        {
            lock (writeLock) {
                if (failed)
                    return;
                try {
                    writer ??= Open();
                    writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}");
                    if (writer.BaseStream.Length >= maximumFileSize)
                        CloseWriter();
                } catch (Exception) {
                    failed = true;
                    CloseWriter();
                }
            }
        }

        /// <summary> Closes the file; later lines are dropped. </summary>
        public void Dispose()
        {
            lock (writeLock) {
                failed = true;
                CloseWriter();
            }
        }

        // Disposing flushes, which can fail again with the error that ended the writing.
        private void CloseWriter()
        {
            var closing = writer;
            writer = null;
            try {
                closing?.Dispose();
            } catch (Exception) {
            }
        }

        private StreamWriter Open()
        {
            Directory.CreateDirectory(directory);
            DeleteOldFiles();
            using var process = Process.GetCurrentProcess();
            // One stamp and a padded part keep the files of a session in name order.
            sessionStamp ??= $"{DateTime.Now:yyyyMMdd-HHmmss}";
            FilePath = Path.Combine(directory,
                $"{prefix}-{sessionStamp}-{process.Id}-{++part:D4}.log");
            var fileWriter = new StreamWriter(new FileStream(FilePath, FileMode.Append,
                FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            fileWriter.WriteLine(DescribeProcess(process));
            return fileWriter;
        }

        // The logs of all Visual Studio versions and hives share the directory.
        private static string DescribeProcess(Process process)
        {
            string name, version;
            try {
                var module = process.MainModule!;
                name = Path.GetFileName(module.FileName);
                version = module.FileVersionInfo.ProductVersion ?? "?";
            } catch (Exception) {
                name = process.ProcessName;
                version = "?";
            }
            var args = Environment.GetCommandLineArgs();
            var index = Array.FindIndex(args, arg =>
                arg.Equals("/rootsuffix", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("-rootsuffix", StringComparison.OrdinalIgnoreCase));
            var rootSuffix = index >= 0 && index + 1 < args.Length ? args[index + 1] : "";
            return $"Process: {name} {version}, root suffix: '{rootSuffix}', pid {process.Id}";
        }

        // Keeps the newest files that fit into the total size, together with the file about to
        // be created at its maximum size.
        private void DeleteOldFiles()
        {
            var kept = maximumFileSize;
            var old = new DirectoryInfo(directory).GetFiles($"{prefix}-*.log")
                .OrderByDescending(file => file.Name, StringComparer.Ordinal)
                .SkipWhile(file => (kept += file.Length) <= maximumTotalSize);
            foreach (var file in old) {
                try {
                    file.Delete();
                } catch (IOException) {
                    // Still open in another Visual Studio instance.
                } catch (UnauthorizedAccessException) {
                }
            }
        }
    }
}
