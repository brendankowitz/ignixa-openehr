// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The summary of one run of the FHIR sync job for one tenant (<see cref="RunFhirSyncCommand"/>). It holds no source
/// value: counts (the fidelity of what it committed and its issue categories included), the window, and fixed sentences.
/// </summary>
/// <param name="TenantId">The tenant the run was for.</param>
/// <param name="Outcome">Whether the run handled every entry of its window.</param>
/// <param name="Window">
/// The window the run read: the planned one, or the one it shrank it to when the planned one did not fit one walk's
/// bounds (empty when there was nothing to read yet).
/// </param>
/// <param name="PagesRead">How many history pages were requested, by every walk of the run.</param>
/// <param name="Counts">How many entries ended in each outcome.</param>
/// <param name="CheckpointAdvanced">Whether the run moved the tenant's checkpoint to the window's end.</param>
/// <param name="Reason">
/// Null when the checkpoint advanced; otherwise a fixed sentence: why the run failed, or why a completed run did not
/// advance it (an empty window, a failed entry that will be retried, another run moved it first).
/// </param>
/// <param name="ForeignEntryError">
/// Null, or the fixed sentence of an entry whose <c>fullUrl</c> is not the source's, which the run failed without
/// recording it (such an entry touches no receipt, so no receipt carries the failure): set whenever the run's walk
/// completed holding one, whether or not the checkpoint advanced and whatever entry the run stopped at. It is
/// independent of <paramref name="Reason"/>.
/// </param>
public sealed record FhirSyncRunView(
    TenantId TenantId,
    FhirSyncRunOutcome Outcome,
    FhirSyncWindow Window,
    int PagesRead,
    FhirSyncCounts Counts,
    bool CheckpointAdvanced,
    string? Reason,
    string? ForeignEntryError = null)
{
    /// <summary>
    /// Gets the engine issues of the conversions this run committed (<see cref="FhirSyncCounts.Committed"/> and
    /// <see cref="FhirSyncCounts.Updated"/>), counted by F130 category code; <see cref="FhirSyncIssueCategories.None"/>
    /// when each was lossless (<see cref="FhirSyncCounts.Lossy"/> 0). The categories, never an issue's text.
    /// </summary>
    public FhirSyncIssueCategories IssueCategories { get; init; } = FhirSyncIssueCategories.None;
}
