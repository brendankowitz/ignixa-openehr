// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>What the differential test asserts for a corpus capture. Every capture has exactly one.</summary>
internal enum OracleDisposition
{
    /// <summary>Ignixa's rows must equal the capture's rows, compared by explicit case.</summary>
    Compare,

    /// <summary>
    /// Ignixa deliberately differs from EHRbase on a shared feature. The test pins Ignixa's rows and asserts the capture
    /// differs, so the entry goes stale (fails) when either side changes.
    /// </summary>
    KnownDifference,

    /// <summary>Ignixa refuses the query as not supported; the test pins the reason's key phrase.</summary>
    IgnixaNotSupported,

    /// <summary>EHRbase refused the query (HTTP 400). The capture is an error probe, not a result set, so there is nothing to compare.</summary>
    OracleRefused,
}
