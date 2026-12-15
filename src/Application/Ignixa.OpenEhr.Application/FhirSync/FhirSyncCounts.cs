// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>How many history entries of one run ended in each <see cref="FhirSyncItemOutcome"/>.</summary>
public sealed record FhirSyncCounts(int Committed, int Updated, int Replayed, int Deleted, int Skipped, int Failed, int Poison, int Deferred)
{
    /// <summary>Gets the counts of a run that handled no entry.</summary>
    public static FhirSyncCounts None { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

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
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "The outcome is not a FhirSyncItemOutcome."),
    };
}
