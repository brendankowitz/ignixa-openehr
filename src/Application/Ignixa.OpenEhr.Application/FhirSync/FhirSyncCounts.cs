// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>How many history entries of one run ended in each <see cref="FhirSyncItemOutcome"/>.</summary>
/// <param name="Committed">Entries committed as a new composition.</param>
/// <param name="Updated">Entries committed as the next version of their composition.</param>
/// <param name="Replayed">Entries whose source version was already committed.</param>
/// <param name="Deleted">Deletions applied.</param>
/// <param name="Skipped">Entries left alone with nothing recorded.</param>
/// <param name="Failed">Failed attempts whose receipt stays pending, and entries with a foreign <c>fullUrl</c>.</param>
/// <param name="Poison">Failed attempts that made their receipt failed for good.</param>
/// <param name="Deferred">Entries left for a later run behind an older version still to be retried.</param>
/// <param name="Lossy">
/// Of <paramref name="Committed"/> and <paramref name="Updated"/>, the entries whose conversion was not lossless: the
/// engine reported issues for it (its fidelity lossy, or unmapped for part of the source, since a committed composition
/// always has content), so the composition does not carry everything the source held. Not an outcome of its own; the
/// run view's <see cref="FhirSyncRunView.IssueCategories"/> counts those issues by category.
/// </param>
/// <param name="Purged">Entries refused because a physical delete erased their source or its Patient.</param>
public sealed record FhirSyncCounts(
    int Committed, int Updated, int Replayed, int Deleted, int Skipped, int Failed, int Poison, int Deferred, int Lossy = 0, int Purged = 0)
{
    /// <summary>Gets the counts of a run that handled no entry.</summary>
    public static FhirSyncCounts None { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>Returns these counts with one more committed or updated entry whose conversion was not lossless.</summary>
    public FhirSyncCounts AddLossy() => this with { Lossy = Lossy + 1 };

    /// <summary>Returns these counts with one more entry of <paramref name="outcome"/>.</summary>
    public FhirSyncCounts Add(FhirSyncItemOutcome outcome) => outcome switch
    {
        FhirSyncItemOutcome.Committed => this with { Committed = Committed + 1 },
        FhirSyncItemOutcome.Updated => this with { Updated = Updated + 1 },
        FhirSyncItemOutcome.Replayed => this with { Replayed = Replayed + 1 },
        FhirSyncItemOutcome.Deleted => this with { Deleted = Deleted + 1 },
        FhirSyncItemOutcome.Skipped => this with { Skipped = Skipped + 1 },
        FhirSyncItemOutcome.Failed => this with { Failed = Failed + 1 },
        FhirSyncItemOutcome.Poison => this with { Poison = Poison + 1 },
        FhirSyncItemOutcome.Deferred => this with { Deferred = Deferred + 1 },
        FhirSyncItemOutcome.Purged => this with { Purged = Purged + 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "The outcome is not a FhirSyncItemOutcome."),
    };
}
