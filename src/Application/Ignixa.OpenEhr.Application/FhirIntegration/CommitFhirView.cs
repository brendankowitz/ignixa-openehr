// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The result of <see cref="CommitFhirCommand"/>, written by <see cref="FhirConnectParametersJson"/>.
/// </summary>
/// <param name="EhrId">The EHR of the source's Patient that holds the composition.</param>
/// <param name="VersionUid">The composition version committed, or for a replay the one the earlier commit committed.</param>
/// <param name="Composition">
/// The content of <paramref name="VersionUid"/> as the store holds it (read back after the commit, or for a replay the
/// earlier commit's content, not this request's conversion); its <c>uid</c> is <paramref name="VersionUid"/>.
/// </param>
/// <param name="Outcome">Whether the composition was created, updated or the commit replayed.</param>
/// <param name="ReceiptRecorded">
/// Whether an ingestion receipt is recorded for the source version, which makes the commit idempotent: false exactly when
/// the source root has no logical id or version id.
/// </param>
/// <param name="Fidelity">The engine's aggregate fidelity of this request's conversion.</param>
/// <param name="Issues">Every engine issue of this request's conversion (warnings only, since an error refuses the commit).</param>
/// <param name="Warnings">The server's own fixed warnings about the commit, such as a commit without a receipt.</param>
/// <remarks>There is no admission flag: a commit happens only for an admitted source, so it is always admitted.</remarks>
public sealed record CommitFhirView(
    Guid EhrId,
    ObjectVersionId VersionUid,
    Composition Composition,
    CommitFhirOutcome Outcome,
    bool ReceiptRecorded,
    Fidelity Fidelity,
    IReadOnlyList<FhirConnectIssue> Issues,
    IReadOnlyList<string> Warnings);
