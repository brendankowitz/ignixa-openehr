// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// What a physical delete removes (<see cref="IPhysicalDelete"/>): an EHR with everything of it
/// (<see cref="CompositionUid"/> null), or one COMPOSITION of the EHR with its whole history.
/// </summary>
/// <param name="EhrId">The EHR, or the EHR the composition belongs to.</param>
/// <param name="CompositionUid">The composition's versioned object uid, or null to name the EHR itself.</param>
public sealed record PurgeTarget(Guid EhrId, Guid? CompositionUid)
{
    /// <summary>Gets a value indicating whether the target is the EHR itself.</summary>
    public bool IsEhr => CompositionUid is null;

    /// <summary>Names the EHR <paramref name="ehrId"/> and everything of it.</summary>
    public static PurgeTarget Ehr(Guid ehrId) => new(ehrId, null);

    /// <summary>Names the composition <paramref name="compositionUid"/> of the EHR <paramref name="ehrId"/>.</summary>
    public static PurgeTarget Composition(Guid ehrId, Guid compositionUid) => new(ehrId, compositionUid);
}
