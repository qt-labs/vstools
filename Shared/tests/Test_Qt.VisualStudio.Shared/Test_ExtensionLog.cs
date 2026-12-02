// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only

namespace Test_Qt.VisualStudio.Shared
{
    [TestClass]
    [DoNotParallelize]
    public class Test_ExtensionLog
    {
        private sealed class Pane : ILogPane
        {
            public List<string> Lines { get; } = [];
            public void WriteLine(string line) => Lines.Add(line);
        }

        private string directory = "";

        [TestInitialize]
        public void CreateDirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Test_ExtensionLog",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void Cleanup()
        {
            ExtensionLog.Verbosity = LogVerbosity.Verbose;
            Directory.Delete(directory, recursive: true);
        }

        private (LogFile File, Pane Pane, ExtensionLog Log) Create()
        {
            var file = new LogFile("test", directory);
            var pane = new Pane();
            return (file, pane, new ExtensionLog(file, pane));
        }

        private static string[] Lines(LogFile file)
        {
            file.Dispose();
            return file.FilePath == null ? [] : File.ReadAllLines(file.FilePath).Skip(1).ToArray();
        }

        [TestMethod]
        public void Writes_All_Levels_To_The_File_And_From_Info_On_To_The_Pane()
        {
            var (file, pane, log) = Create();
            log.Verbose("v");
            log.Info("i");
            log.Warning("w");
            log.Error("e", new InvalidOperationException("boom"));

            var lines = Lines(file);
            Assert.EndsWith("[Verbose] v", lines[0]);
            Assert.EndsWith("[Info] i", lines[1]);
            Assert.EndsWith("[Warning] w", lines[2]);
            Assert.EndsWith("[Error] e", lines[3]);
            Assert.Contains("InvalidOperationException: boom", lines[4]);
            Assert.AreEqual("[Info] i", pane.Lines[0]);
            Assert.AreEqual("[Warning] w", pane.Lines[1]);
            Assert.StartsWith("[Error] e", pane.Lines[2]);
            Assert.HasCount(3, pane.Lines);
        }

        [TestMethod]
        public void Normal_Leaves_Out_Verbose()
        {
            ExtensionLog.Verbosity = LogVerbosity.Normal;
            var (file, _, log) = Create();
            log.Verbose("v");
            log.Info("i");

            var lines = Lines(file);
            Assert.AreEqual(1, lines.Length);
            Assert.EndsWith("[Info] i", lines[0]);
        }

        [TestMethod]
        public void Off_Writes_Nothing()
        {
            ExtensionLog.Verbosity = LogVerbosity.Off;
            var (file, pane, log) = Create();
            log.Error("e");

            Assert.AreEqual(0, Lines(file).Length);
            Assert.IsEmpty(pane.Lines);
        }
    }
}
