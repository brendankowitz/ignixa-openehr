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
    /// tenant's template maps nothing of it, it is a deletion the tenant ignores or that has no composition to delete, or
    /// its source version failed for good in an earlier run (counted <see cref="Poison"/> then, not again).
    /// </summary>
    Skipped,

    /// <summary>
    /// The attempt failed and was recorded on the source version's receipt, which stays pending: a later run tries it
    /// again (tag <c>failed</c>). An entry whose <c>fullUrl</c> is not the source's also counts failed, with nothing
    /// recorded (it touches no receipt) and without holding the checkpoint; the run view reports it as
    /// <see cref="FhirSyncRunView.ForeignEntryError"/>.
    /// </summary>
    Failed,

    /// <summary>
    /// The attempt failed and was recorded on the source version's receipt, and it was the receipt's last attempt
    /// (<c>MaxAttempts</c>): the version failed for good (tag <c>poison</c>). Counted once per source version, by the run
    /// whose attempt failed it.
    /// </summary>
    Poison,

    /// <summary>
    /// An older version of the same resource failed in this run and will be retried, so this version was left for a later
    /// run with nothing recorded, and it holds the checkpoint like that failure (tag <c>deferred</c>): versions are
    /// applied in the order they were made.
    /// </summary>
    Deferred,

    /// <summary>
    /// The source version, its resource or its Patient was erased by a physical delete, so the store refused it, at the
    /// commit or at the failure record (tag <c>purged</c>): nothing was written or recorded (no receipt names the erased
    /// source), and it is terminal: it is not retried, does not hold the checkpoint and defers no newer version, which a
    /// later entry of the same source meets in its turn. Store refusals only: an erased version that a newer version
    /// supersedes is <see cref="Skipped"/> before it reaches the store, and one whose receipt is committed is
    /// <see cref="Replayed"/>.
    /// </summary>
    Purged,
}
