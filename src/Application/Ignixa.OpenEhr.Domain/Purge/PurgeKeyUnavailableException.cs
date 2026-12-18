// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// A source key digest was needed under a purge key the <see cref="IPurgeKeyProvider"/> does not have: the tenant has no
/// current key, or a kept digest names a key that is no longer retained. Thrown so the operation fails closed: a physical
/// delete changes nothing, and a tombstone check never answers "not tombstoned" for a digest it could not rebuild. The
/// message names no key material.
/// </summary>
public sealed class PurgeKeyUnavailableException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="PurgeKeyUnavailableException"/> class.</summary>
    public PurgeKeyUnavailableException()
        : base("The purge key needed for the source key digest is not available.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PurgeKeyUnavailableException"/> class.</summary>
    public PurgeKeyUnavailableException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PurgeKeyUnavailableException"/> class.</summary>
    public PurgeKeyUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
