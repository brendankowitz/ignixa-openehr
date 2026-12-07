// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>A contribution to commit: one or more versions committed atomically under one audit.</summary>
public sealed class OpenEhrNewContribution
{
    /// <exception cref="ArgumentException"><paramref name="versions"/> is empty or holds a null.</exception>
    public OpenEhrNewContribution(IReadOnlyList<OpenEhrUpdateVersion> versions, OpenEhrUpdateAudit audit)
    {
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(audit);
        OpenEhrUpdateVersion[] copy = [.. versions];
        if (copy.Length == 0 || copy.Contains(null))
        {
            throw new ArgumentException("A contribution needs at least one version and no null versions.", nameof(versions));
        }

        Versions = copy;
        Audit = audit;
    }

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
