// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only

using Qt.VisualStudio.Shared.Notifications;

namespace Test_Qt.VisualStudio.Shared
{
    [TestClass]
    public sealed class Test_NotificationCommandParameter
    {
        [TestMethod]
        public void Parses_What_It_Formats()
        {
            var id = Guid.NewGuid();

            var parameter = NotificationCommandParameter.Format(id, "open|whats-new");

            Assert.IsTrue(NotificationCommandParameter.TryParse(parameter, out var parsedId,
                out var actionId));
            Assert.AreEqual(id, parsedId);
            Assert.AreEqual("open|whats-new", actionId);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("open")]
        [DataRow("|open")]
        [DataRow("not-a-guid|open")]
        [DataRow("6f9619ff-8b86-d011-b42d-00c04fc964ff|")]
        [DataRow("6f9619ff-8b86-d011-b42d-00c04fc964ff| ")]
        public void Rejects_Malformed_Parameters(string? parameter)
        {
            Assert.IsFalse(NotificationCommandParameter.TryParse(parameter, out _, out _));
        }
    }
}
