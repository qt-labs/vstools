// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only

namespace Test_Qt.VisualStudio.Shared
{
    [TestClass]
    public class Test_LogFile
    {
        private string directory = "";

        [TestInitialize]
        public void CreateDirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Test_LogFile",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void DeleteDirectory() => Directory.Delete(directory, recursive: true);

        [TestMethod]
        public void Writes_Lines_To_One_File()
        {
            var log = new LogFile("test", directory);
            log.Write("Info", "first");
            log.Write("Verbose", "second");
            log.Dispose();
            log.Write("Info", "after dispose");

            var lines = File.ReadAllLines(log.FilePath!);
            Assert.AreEqual(3, lines.Length);
            Assert.StartsWith("Process: ", lines[0]);
            Assert.EndsWith("[Info] first", lines[1]);
            Assert.EndsWith("[Verbose] second", lines[2]);
        }

        [TestMethod]
        public void Creates_No_File_Without_A_Line()
        {
            var log = new LogFile("test", directory);
            Assert.IsNull(log.FilePath);
            Assert.AreEqual(0, Directory.GetFiles(directory).Length);
        }

        [TestMethod]
        public void Keeps_The_Newest_Files_Within_The_Total_Size()
        {
            for (var i = 0; i < 13; ++i) {
                File.WriteAllText(Path.Combine(directory, $"test-20260101-0000{i:00}-1.log"),
                    new string('x', 100));
            }
            File.WriteAllText(Path.Combine(directory, "other-20260101-000000-1.log"), "");

            // Room for nine old files besides the new one at its maximum size.
            using (var log = new LogFile("test", directory, maximumFileSize: 100,
                maximumTotalSize: 1000)) {
                log.Write("Info", "new");
            }

            Assert.AreEqual(10, Directory.GetFiles(directory, "test-*.log").Length);
            Assert.IsTrue(File.Exists(Path.Combine(directory, "other-20260101-000000-1.log")));
            Assert.IsFalse(File.Exists(Path.Combine(directory, "test-20260101-000003-1.log")));
            Assert.IsTrue(File.Exists(Path.Combine(directory, "test-20260101-000004-1.log")));
        }

        [TestMethod]
        public void Continues_In_A_New_File_When_The_File_Is_Full()
        {
            using (var log = new LogFile("test", directory, maximumFileSize: 200)) {
                for (var i = 0; i < 10; ++i)
                    log.Write("Info", new string('x', 50));
            }

            var files = Directory.GetFiles(directory, "test-*.log");
            Assert.IsGreaterThan(1, files.Length, string.Join(", ", files));
            foreach (var file in files)
                Assert.StartsWith("Process: ", File.ReadAllLines(file)[0]);
        }

        [TestMethod]
        public void Keeps_The_Newest_Parts_Of_A_Long_Session()
        {
            // Every line ends its file; the files are well below 400 bytes each.
            using (var log = new LogFile("test", directory, maximumFileSize: 1,
                maximumTotalSize: 2000)) {
                for (var i = 1; i <= 25; ++i)
                    log.Write("Info", $"line {i}");
            }

            var files = Directory.GetFiles(directory, "test-*.log")
                .OrderBy(file => file, StringComparer.Ordinal)
                .ToList();
            Assert.IsTrue(files.Count is > 4 and < 25, files.Count.ToString());
            // The newest file counts with its maximum size of one byte when the others are kept.
            Assert.IsLessThan(2000, files.SkipLast(1).Sum(file => new FileInfo(file).Length));
            var first = 26 - files.Count;
            for (var i = 0; i < files.Count; ++i)
                Assert.EndsWith($"[Info] line {first + i}", File.ReadAllLines(files[i])[1]);
        }

        [TestMethod]
        public void Does_Not_Throw_When_The_Directory_Cannot_Be_Created()
        {
            var blocked = Path.Combine(directory, "file");
            File.WriteAllText(blocked, "");

            var log = new LogFile("test", Path.Combine(blocked, "logs"));
            log.Write("Info", "dropped");

            Assert.IsNull(log.FilePath);
        }
    }
}
