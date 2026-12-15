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

    /// <summary>The stored composition's source version is not older than the deletion's; nothing was written.</summary>
    Superseded = 5,

    /// <summary>
    /// An earlier attempt of the deletion was refused and the caller asked for that refusal to stand: nothing supersedes
    /// the deletion, so it was not planned and nothing was written.
    /// </summary>
    Refused = 6,
}
