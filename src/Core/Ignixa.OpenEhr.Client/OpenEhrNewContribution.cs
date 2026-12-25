// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client;

/// <summary>A contribution to commit: one or more versions committed atomically under one audit.</summary>
public sealed class OpenEhrNewContribution
{
    // Mirrors the server's text for the same refusal.
    private const string OneDirectoryChangeMessage = "versions: a contribution can change the EHR's directory only once.";

    /// <exception cref="ArgumentException">
    /// <paramref name="versions"/> is empty, holds a null, or holds more than one version whose data is a FOLDER. A delete
    /// without data that targets the directory cannot be told from one that targets a composition, so only the server
    /// refuses a second directory change of that kind.
    /// </exception>
    public OpenEhrNewContribution(IReadOnlyList<OpenEhrUpdateVersion> versions, OpenEhrUpdateAudit audit)
    {
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(audit);
        OpenEhrUpdateVersion[] copy = [.. versions];
        if (copy.Length == 0 || copy.Contains(null))
        {
            throw new ArgumentException("A contribution needs at least one version and no null versions.", nameof(versions));
        }

        if (copy.Count(version => version.Data is Folder) > 1)
        {
            throw new ArgumentException(OneDirectoryChangeMessage, nameof(versions));
        }

        Versions = Array.AsReadOnly(copy);
        Audit = audit;
    }

    /// <summary>The checked versions: a read-only snapshot, so later changes to the list passed to the constructor do not reach it.</summary>
    public IReadOnlyList<OpenEhrUpdateVersion> Versions { get; }

    public OpenEhrUpdateAudit Audit { get; }

    internal void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("versions");
        foreach (OpenEhrUpdateVersion version in Versions)
        {
            version.WriteTo(writer);
        }

        writer.WriteEndArray();
        writer.WritePropertyName("audit");
        Audit.WriteTo(writer);
        writer.WriteEndObject();
    }
}
