// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace QtVsTools.Test.Core
{
    using QtVsTools.TestAdapter;

    [TestClass]
    public class Test_QtTestPage
    {
        [TestMethod]
        public void Test_ValidateFileName()
        {
            Assert.IsNull(QtTestPage.ValidateFileName(null));
            Assert.IsNull(QtTestPage.ValidateFileName(@"C:\Temp\out.xml"));
            Assert.IsNotNull(QtTestPage.ValidateFileName(@"C:\Temp\a,b.xml"));
            Assert.IsNotNull(QtTestPage.ValidateFileName("out.xml"));
            Assert.IsNotNull(QtTestPage.ValidateFileName("-"));
            Assert.IsNull(QtTestPage.ValidateFileName(@"\\server\share\out.xml"));
            Assert.IsNotNull(QtTestPage.ValidateFileName("C:out.xml"));
            Assert.IsNotNull(QtTestPage.ValidateFileName(@"\out.xml"));
            Assert.IsNotNull(QtTestPage.ValidateFileName(@"C:\Temp\out?.xml"));
        }
    }
}
