// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System.Runtime.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace QtVsTools.Test.Core
{
    using QtVsTools.Core.Options;

    [TestClass]
    public class Test_QtOptionsPage
    {
        [TestMethod]
        public void Test_UpdateQtInstallationIsIndependentOfUpdateProjectFormat()
        {
            var qtInstallation = QtOptionsPage.UpdateQtInstallation;
            var projectFormat = QtOptionsPage.UpdateProjectFormat;
            try {
                QtOptionsPage.UpdateQtInstallation = true;
                QtOptionsPage.UpdateProjectFormat = false;
                Assert.IsTrue(QtOptionsPage.UpdateQtInstallation);

                // DialogPage cannot be constructed outside Visual Studio.
                var page = (QtOptionsPage)FormatterServices.GetUninitializedObject(
                    typeof(QtOptionsPage));
                QtOptionsPage.UpdateProjectFormat = true;
                page.UpdateQtInstallationOption = false;
                Assert.IsFalse(QtOptionsPage.UpdateQtInstallation);
                Assert.IsTrue(QtOptionsPage.UpdateProjectFormat);
                Assert.IsFalse(page.UpdateQtInstallationOption);
            } finally {
                QtOptionsPage.UpdateQtInstallation = qtInstallation;
                QtOptionsPage.UpdateProjectFormat = projectFormat;
            }
        }
    }
}
