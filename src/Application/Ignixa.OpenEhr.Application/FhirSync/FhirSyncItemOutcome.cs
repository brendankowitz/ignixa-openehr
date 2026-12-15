// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// What one run of the FHIR sync job did with one history entry (<see cref="FhirSyncCounts"/>), also the
/// <c>outcome</c> tag of the <c>fhir_sync.items</c> counter (<see cref="FhirSyncMetrics"/>).
/// </summary>
public enum FhirSyncItemOutcome
{
    /// <summary>A new composition was committed for the resource (tag <c>committed</c>).</summary>
    Committed,

    /// <summary>The resource's composition got a new version (tag <c>updated</c>).</summary>
    Updated,

    /// <summary>The source version was already committed; nothing was written (tag <c>replayed</c>).</summary>
    Replayed,

    /// <summary>The resource's composition got a deleted version (tag <c>deleted</c>).</summary>
    Deleted,

    /// <summary>
    /// The entry was left alone with nothing recorded (tag <c>skipped</c>): it is not usable (no version or instant), the
    /// tenant's template maps nothing of it, or it is a deletion the tenant ignores or that has no composition to delete.
    /// </summary>
    Skipped,

    /// <summary>The attempt failed and was recorded on the source version's receipt (tag <c>failed</c>).</summary>
    Failed,

    /// <summary>The source version had failed for good before this run, so it was not attempted (tag <c>poison</c>).</summary>
    Poison,
}
