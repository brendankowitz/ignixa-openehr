// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>The two wire shapes EHRbase read back.</summary>
internal enum CompositionOracleFormat
{
    /// <summary><c>flat.json</c>, read with <see cref="FlatFormat"/>.</summary>
    Flat,

    /// <summary><c>structured.json</c>, read with <see cref="StructuredFormat"/>.</summary>
    Structured,
}
