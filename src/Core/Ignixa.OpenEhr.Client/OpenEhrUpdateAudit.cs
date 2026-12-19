// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client;

/// <summary>The client's half of an <c>AUDIT_DETAILS</c> (<c>UPDATE_AUDIT</c>); the server fills in the commit time.</summary>
public sealed class OpenEhrUpdateAudit
{
    private readonly string? _systemId;

    public OpenEhrUpdateAudit(DvCodedText changeType, PartyProxy committer)
    {
        ArgumentNullException.ThrowIfNull(changeType);
        ArgumentNullException.ThrowIfNull(committer);
        ChangeType = changeType;
        Committer = committer;
    }

    public DvCodedText ChangeType { get; }

    public PartyProxy Committer { get; }

    /// <summary>The id of the system the commit comes from; left out of the body when null.</summary>
    /// <exception cref="ArgumentException">The value holds an unpaired surrogate, which the JSON writer would send as U+FFFD. The value is not quoted.</exception>
    public string? SystemId
    {
        get => _systemId;
        init => _systemId = value is null ? null : Utf8Text.RequireValid(value, nameof(value));
    }

    public DvText? Description { get; init; }

    internal void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("_type", "UPDATE_AUDIT");
        if (SystemId is not null)
        {
            writer.WriteString("system_id", SystemId);
        }

        writer.WritePropertyName("change_type");
        OpenEhrJson.Serialize(writer, ChangeType);
        if (Description is not null)
        {
            writer.WritePropertyName("description");
            OpenEhrJson.Serialize(writer, Description);
        }

        writer.WritePropertyName("committer");
        OpenEhrJson.Serialize(writer, Committer);
        writer.WriteEndObject();
    }
}
