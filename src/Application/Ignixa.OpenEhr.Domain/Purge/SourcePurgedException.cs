// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// <see cref="Storage.IIngestionStore.RecordFailureAsync"/> was asked to record a failed attempt of a FHIR source version a
/// physical delete erased (its version digest, or its source's resource digest, is kept by a tombstone): the store
/// records nothing, so no receipt brings the erased source's raw key back. Thrown only by a store that implements
/// <see cref="IPhysicalDelete"/>. The message is fixed and names no source; the caller knows the key it asked about.
/// </summary>
public sealed class SourcePurgedException : InvalidOperationException
{
    private const string FixedMessage = "The FHIR source was physically deleted from this server; nothing was recorded for it.";

    /// <summary>Initializes a new instance of the <see cref="SourcePurgedException"/> class with the fixed message.</summary>
    public SourcePurgedException()
        : base(FixedMessage)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SourcePurgedException"/> class.</summary>
    public SourcePurgedException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SourcePurgedException"/> class.</summary>
    public SourcePurgedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}