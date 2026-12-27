// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// One version in a simplified-format contribution (<see cref="OpenEhrNewSimplifiedContribution"/>): an <c>UPDATE_VERSION</c>
/// whose <c>data</c> is a COMPOSITION in FLAT or STRUCTURED, or, made by <see cref="Delete"/>, a delete without data. Omit
/// <see cref="PrecedingVersionUid"/> to create a composition; set it to the version being replaced to update one. The commit
/// audit's change type decides the operation (249 create, 250, 251 or 252 update, 523 delete), as for any contribution.
/// </summary>
public sealed class OpenEhrSimplifiedVersion
{
    private readonly string? _precedingVersionUid;

    public OpenEhrSimplifiedVersion(OpenEhrSimplifiedComposition data, DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit)
        : this(lifecycleState, commitAudit)
    {
        ArgumentNullException.ThrowIfNull(data);
        Data = data;
    }

    private OpenEhrSimplifiedVersion(DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit)
    {
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentNullException.ThrowIfNull(commitAudit);
        LifecycleState = lifecycleState;
        CommitAudit = commitAudit;
    }

    /// <summary>The composition the version commits; null for a delete made by <see cref="Delete"/>.</summary>
    public OpenEhrSimplifiedComposition? Data { get; }

    public DvCodedText LifecycleState { get; }

    public OpenEhrUpdateAudit CommitAudit { get; }

    /// <exception cref="ArgumentException">The value is not an <c>OBJECT_VERSION_ID</c>.</exception>
    public string? PrecedingVersionUid
    {
        get => _precedingVersionUid;
        init => _precedingVersionUid = ContributionJson.CheckPrecedingVersionUid(value, nameof(value));
    }

    /// <summary>
    /// A delete that carries no data (change type 523 and lifecycle state 523 <c>deleted</c>, both in the <c>openehr</c>
    /// terminology) of the composition whose latest version is <paramref name="precedingVersionUid"/>. A simplified contribution
    /// carries compositions only: the server refuses with 400 a delete whose preceding version is the EHR's directory, which the
    /// client cannot tell from a composition's.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="precedingVersionUid"/> is not an <c>OBJECT_VERSION_ID</c>, or a code is not 523 in the <c>openehr</c>
    /// terminology; the server refuses a delete with any other code.
    /// </exception>
    public static OpenEhrSimplifiedVersion Delete(string precedingVersionUid, DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit)
    {
        ArgumentNullException.ThrowIfNull(precedingVersionUid);
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentNullException.ThrowIfNull(commitAudit);
        ContributionJson.CheckPrecedingVersionUid(precedingVersionUid, nameof(precedingVersionUid));
        DeleteCodes.Require(lifecycleState, commitAudit.ChangeType, nameof(lifecycleState), nameof(commitAudit));
        return new OpenEhrSimplifiedVersion(lifecycleState, commitAudit) { PrecedingVersionUid = precedingVersionUid };
    }

    /// <summary>Writes the version, its data embedded as the snapshot's JSON, byte for byte.</summary>
    /// <exception cref="ArgumentException">
    /// This is a delete whose codes, or their terminology, were changed after it was made; the parameter name is <c>contribution</c>.
    /// </exception>
    internal void WriteTo(Utf8JsonWriter writer)
    {
        if (Data is null)
        {
            DeleteCodes.Require(LifecycleState, CommitAudit.ChangeType, "contribution", "contribution");
        }

        // The snapshot was checked when it was made and cannot change, so the writer need not parse it again.
        OpenEhrSimplifiedComposition? data = Data;
        ContributionJson.WriteVersion(
            writer, PrecedingVersionUid, LifecycleState, data is null ? null : w => w.WriteRawValue(data.Utf8Json, skipInputValidation: true), CommitAudit);
    }
}
