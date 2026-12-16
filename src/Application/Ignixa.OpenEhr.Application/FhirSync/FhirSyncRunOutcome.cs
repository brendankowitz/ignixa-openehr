// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>How one run of the FHIR sync job ended (<see cref="FhirSyncRunView.Outcome"/>).</summary>
public enum FhirSyncRunOutcome
{
    /// <summary>
    /// Every entry of the window was handled (each committed, updated, replayed, deleted, skipped, failed or poison);
    /// the checkpoint advanced unless <see cref="FhirSyncRunView.Reason"/> says why not. An entry whose <c>fullUrl</c> is
    /// not the source's, which the run failed without recording it, is reported by
    /// <see cref="FhirSyncRunView.ForeignEntryError"/>, not by <see cref="FhirSyncRunView.Reason"/>.
    /// </summary>
    Completed,

    /// <summary>
    /// The run stopped before handling every entry of the window (the history walk stopped, a source read failed, the
    /// run's Patient reads or time ran out, or the tenant's FHIR Connect configuration changed); the checkpoint did not
    /// move, and <see cref="FhirSyncRunView.Reason"/> says why.
    /// </summary>
    Failed,
}
