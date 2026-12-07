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
/// versioned object; set it to the version being replaced to modify one.
/// </summary>
public sealed class OpenEhrUpdateVersion
{
    private readonly string? _precedingVersionUid;

    /// <exception cref="ArgumentException"><paramref name="data"/> is not a COMPOSITION, EHR_STATUS or FOLDER.</exception>
    public OpenEhrUpdateVersion(Locatable data, DvCodedText lifecycleState, OpenEhrUpdateAudit commitAudit)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentNullException.ThrowIfNull(commitAudit);
        if (data is not (Composition or EhrStatus or Folder))
        {
            throw new ArgumentException("Only a COMPOSITION, EHR_STATUS or FOLDER can be committed as a version.", nameof(data));
        }

        Data = data;
        LifecycleState = lifecycleState;
        CommitAudit = commitAudit;
    }

    public Locatable Data { get; }

    public DvCodedText LifecycleState { get; }

    public OpenEhrUpdateAudit CommitAudit { get; }

    /// <exception cref="ArgumentException">The value is not an <c>OBJECT_VERSION_ID</c>.</exception>
    public string? PrecedingVersionUid
    {
        get => _precedingVersionUid;
        init => _precedingVersionUid = value is null || ObjectVersionId.TryParse(value, out _)
            ? value
            : throw new ArgumentException("The preceding version uid must be an OBJECT_VERSION_ID.", nameof(value));
    }

    internal void WriteTo(Utf8JsonWriter writer)
    {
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
        writer.WritePropertyName("data");
        OpenEhrJson.Serialize(writer, Data);
        writer.WritePropertyName("commit_audit");
        CommitAudit.WriteTo(writer);
        writer.WriteEndObject();
    }
}
