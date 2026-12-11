// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Aql;

/// <summary>What an <see cref="AqlExecutionResult.NotSupported"/> result refuses.</summary>
public enum AqlNotSupportedScope
{
    /// <summary>
    /// This query cannot be executed by this store: a construct it uses, a value bound to it, or the size of its result.
    /// The caller can change the request and try again.
    /// </summary>
    Query,

    /// <summary>This store does not execute AQL at all; no change to the request helps.</summary>
    Store,
}
