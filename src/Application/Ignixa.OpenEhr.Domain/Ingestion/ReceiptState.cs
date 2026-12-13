// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>The processing state of an ingestion receipt.</summary>
public enum ReceiptState
{
    /// <summary>Not yet committed; failed attempts so far are below the maximum.</summary>
    Pending = 1,

    /// <summary>Committed; terminal.</summary>
    Committed = 2,

    /// <summary>Failed attempts reached the maximum.</summary>
    Failed = 3,
}
