// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only

using Qt.VisualStudio.Shared.WhatsNew;

namespace Test_Qt.VisualStudio.Shared
{
    [TestClass]
    public class Test_WhatsNewPage
    {
        [TestMethod]
        public void Startup_NoVersionSeen_IsFirstRun()
        {
            Assert.AreEqual(WhatsNewStartup.FirstRun, WhatsNewPage.GetStartup(null, "1.2.0"));
            Assert.AreEqual(WhatsNewStartup.FirstRun, WhatsNewPage.GetStartup(" ", "1.2.0"));
        }

        [TestMethod]
        public void Startup_SameVersionSeen_IsNone()
        {
            Assert.AreEqual(WhatsNewStartup.None, WhatsNewPage.GetStartup("1.2.0", "1.2.0"));
            Assert.AreEqual(WhatsNewStartup.None,
                WhatsNewPage.GetStartup("1.2.0-Beta", "1.2.0-beta"));
        }

        [TestMethod]
        public void Startup_OtherVersionSeen_IsUpdated()
        {
            Assert.AreEqual(WhatsNewStartup.Updated, WhatsNewPage.GetStartup("1.1.0", "1.2.0"));
        }

        [TestMethod]
        public void Render_SetsTheTheme()
        {
            Assert.AreEqual("<html data-theme=\"dark\">",
                WhatsNewPage.Render("<html data-theme=\"THEME\">", "dark"));
        }

        [TestMethod]
        public void ExternalLink_OnlyWebAddresses()
        {
            Assert.AreEqual("https://www.qt.io/", WhatsNewPage.GetExternalLink("https://www.qt.io"));
            Assert.AreEqual("http://qt.io/a?b=c", WhatsNewPage.GetExternalLink("http://qt.io/a?b=c"));
            Assert.IsNull(WhatsNewPage.GetExternalLink("file:///C:/page.html"));
            Assert.IsNull(WhatsNewPage.GetExternalLink("qtbridge://open-settings"));
            Assert.IsNull(WhatsNewPage.GetExternalLink("not a url"));
        }

        [TestMethod]
        public void Action_OnlyOfTheScheme()
        {
            Assert.AreEqual("open-settings",
                WhatsNewPage.GetAction("qtbridge://open-settings", "qtbridge"));
            Assert.AreEqual("create-project",
                WhatsNewPage.GetAction("QtBridge://create-project/", "qtbridge"));
            Assert.IsNull(WhatsNewPage.GetAction("qtvstools://open-settings", "qtbridge"));
            Assert.IsNull(WhatsNewPage.GetAction("https://www.qt.io", "qtbridge"));
            Assert.IsNull(WhatsNewPage.GetAction("not a url", "qtbridge"));
        }
    }
}
