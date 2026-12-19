// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// One version in a new contribution (<c>UPDATE_VERSION</c>). Omit <see cref="PrecedingVersionUid"/> to create a new
/// versioned object; set it to the version being replaced to modify one. A version that carries a FOLDER creates, updates
/// or deletes the EHR's directory; <see cref="Delete"/> makes a delete that carries no data.
/// </summary>
public sealed class OpenEhrUpdateVersion
{
    private const string PrecedingVersionUidMessage = "The preceding version uid must be an OBJECT_VERSION_ID.";

    private const string DeletedCode = "523";

    private readonly string? _precedingVersionUid;

    /// <exception cref="ArgumentException"><paramref name="data"/> is not a COMPOSITION, EHR_STATUS or FOLDER.</exception>
    public OpenEhrUpdateVersion(Locatable data, DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit)
        : this(lifecycleState, commitAudit)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data is not (Composition or EhrStatus or Folder))
        {
            throw new ArgumentException("Only a COMPOSITION, EHR_STATUS or FOLDER can be committed as a version.", nameof(data));
        }

        Data = data;
    }

    private OpenEhrUpdateVersion(DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit)
    {
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentNullException.ThrowIfNull(commitAudit);
        LifecycleState = lifecycleState;
        CommitAudit = commitAudit;
    }

    /// <summary>The COMPOSITION, EHR_STATUS or FOLDER the version commits; null for a delete made by <see cref="Delete"/>.</summary>
    public Locatable? Data { get; }

    public DvCodedText LifecycleState { get; }

    public OpenEhrUpdateAudit CommitAudit { get; }

    /// <exception cref="ArgumentException">The value is not an <c>OBJECT_VERSION_ID</c>.</exception>
    public string? PrecedingVersionUid
    {
        get => _precedingVersionUid;
        init => _precedingVersionUid = value is null || ObjectVersionId.TryParse(value, out _)
            ? value
            : throw new ArgumentException(PrecedingVersionUidMessage, nameof(value));
    }

    /// <summary>
    /// A delete that carries no data (change type 523, lifecycle state 523 <c>deleted</c>). The server takes what is deleted,
    /// a composition or the EHR's directory, from the stored kind of <paramref name="precedingVersionUid"/>, so whether
    /// this counts as a directory change is known only to the server.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="precedingVersionUid"/> is not an <c>OBJECT_VERSION_ID</c>, the change type of <paramref name="commitAudit"/>
    /// is not 523, or <paramref name="lifecycleState"/> is not 523; the server refuses a delete with any other code.
    /// </exception>
    public static OpenEhrUpdateVersion Delete(string precedingVersionUid, DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit)
    {
        ArgumentNullException.ThrowIfNull(precedingVersionUid);
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentNullException.ThrowIfNull(commitAudit);
        if (!ObjectVersionId.TryParse(precedingVersionUid, out _))
        {
            throw new ArgumentException(PrecedingVersionUidMessage, nameof(precedingVersionUid));
        }

        RequireDeleteCodes(lifecycleState, commitAudit, nameof(lifecycleState), nameof(commitAudit));
        return new OpenEhrUpdateVersion(lifecycleState, commitAudit) { PrecedingVersionUid = precedingVersionUid };
    }

    // The RM objects are the caller's and stay mutable, so the codes are checked again when the version is written.
    private static void RequireDeleteCodes(DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit, string lifecycleStateParam, string commitAuditParam)
    {
        if (commitAudit.ChangeType.DefiningCode?.CodeString != DeletedCode)
        {
            throw new ArgumentException("A delete's commit audit must have change type 523 (deleted).", commitAuditParam);
        }

        if (lifecycleState.DefiningCode?.CodeString != DeletedCode)
        {
            throw new ArgumentException("A delete's lifecycle state must be 523 (deleted).", lifecycleStateParam);
        }
    }

    /// <exception cref="ArgumentException">
    /// This is a delete made by <see cref="Delete"/> whose change type or lifecycle state code was changed after it was made;
    /// the parameter name is <c>contribution</c>.
    /// </exception>
    internal void WriteTo(Utf8JsonWriter writer)
    {
        if (Data is null)
        {
            RequireDeleteCodes(LifecycleState, CommitAudit, "contribution", "contribution");
        }

        writer.WriteStartObject();
        if (PrecedingVersionUid is not null)
        {
            writer.WriteStartObject("preceding_version_uid");
            writer.WriteString("_type", "OBJECT_VERSION_ID");
            writer.WriteString("value", PrecedingVersionUid);
            writer.WriteEndObject();
        }

        writer.WritePropertyName("lifecycle_state");
        OpenEhrJson.Serialize(writer, LifecycleState);
        if (Data is not null)
        {
            writer.WritePropertyName("data");
            OpenEhrJson.Serialize(writer, Data);
        }

        writer.WritePropertyName("commit_audit");
        CommitAudit.WriteTo(writer);
        writer.WriteEndObject();
    }
}
