// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Lets the compiler emit init-only setters and records, which need this type, for .NET
    /// Framework and .NET Standard, whose base class library lacks it.
    /// </summary>
    internal static class IsExternalInit;
}
#endif
