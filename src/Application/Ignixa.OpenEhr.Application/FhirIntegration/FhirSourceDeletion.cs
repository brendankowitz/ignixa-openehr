// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>What <see cref="FhirSourceCommitter.DeleteAsync"/> did with a FHIR resource's deletion.</summary>
internal enum FhirSourceDeletion
{
    /// <summary>The associated composition got a deleted version, committed with the deletion's receipt.</summary>
    Deleted = 1,

    /// <summary>The deletion's receipt was already committed; nothing was written.</summary>
    Replayed = 2,

    /// <summary>No composition is associated with the resource; nothing was written.</summary>
    NoAssociation = 3,

    /// <summary>The associated composition's latest version is already a deletion; nothing was written.</summary>
    AlreadyDeleted = 4,

    /// <summary>A newer version of the resource is committed (the caller's superseded check); nothing was written.</summary>
    Superseded = 5,
}
