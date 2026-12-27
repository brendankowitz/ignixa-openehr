// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The JSON envelope of a new contribution (<c>{"versions": [...], "audit": ...}</c>) and of each <c>UPDATE_VERSION</c> in it,
/// shared by the canonical and the simplified contribution, which differ only in how a version's <c>data</c> is written.
/// </summary>
internal static class ContributionJson
{
    private const string PrecedingVersionUidMessage = "The preceding version uid must be an OBJECT_VERSION_ID.";

    /// <exception cref="ArgumentException"><paramref name="value"/> is not null and not an <c>OBJECT_VERSION_ID</c>.</exception>
    public static string? CheckPrecedingVersionUid(string? value, string paramName)
        => value is null || ObjectVersionId.TryParse(value, out _) ? value : throw new ArgumentException(PrecedingVersionUidMessage, paramName);

    public static void WriteContribution<TVersion>(Utf8JsonWriter writer, IReadOnlyList<TVersion> versions, Action<TVersion, Utf8JsonWriter> writeVersion, OpenEhrUpdateAudit audit)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("versions");
        foreach (TVersion version in versions)
        {
            writeVersion(version, writer);
        }

        writer.WriteEndArray();
        writer.WritePropertyName("audit");
        audit.WriteTo(writer);
        writer.WriteEndObject();
    }

    /// <param name="writeData">Writes the value of <c>data</c>; null for a version without data, which has no <c>data</c> member.</param>
    public static void WriteVersion(Utf8JsonWriter writer, string? precedingVersionUid, DvCodedText lifecycleState, Action<Utf8JsonWriter>? writeData, OpenEhrUpdateAudit commitAudit)
    {
        writer.WriteStartObject();
        if (precedingVersionUid is not null)
        {
            writer.WriteStartObject("preceding_version_uid");
            writer.WriteString("_type", "OBJECT_VERSION_ID");
            writer.WriteString("value", precedingVersionUid);
            writer.WriteEndObject();
        }

        writer.WritePropertyName("lifecycle_state");
        OpenEhrJson.Serialize(writer, lifecycleState);
        if (writeData is not null)
        {
            writer.WritePropertyName("data");
            writeData(writer);
        }

        writer.WritePropertyName("commit_audit");
        commitAudit.WriteTo(writer);
        writer.WriteEndObject();
    }
}
