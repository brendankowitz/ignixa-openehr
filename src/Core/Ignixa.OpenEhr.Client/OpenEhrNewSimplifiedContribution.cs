// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// A contribution whose compositions are in one simplified format, committed atomically under one audit with
/// <see cref="OpenEhrClient.CreateSimplifiedContributionAsync"/>. The envelope is the canonical <c>NewContribution</c> JSON;
/// each version's <c>data</c> is its composition's JSON embedded as it is, and a delete has none. Every composition is read
/// against the one template id the request names.
/// </summary>
public sealed class OpenEhrNewSimplifiedContribution
{
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a defined format.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="versions"/> is empty, holds a null, or holds a version whose data is in another format than
    /// <paramref name="format"/>, which the request's one media type could not describe. The message never quotes the data.
    /// </exception>
    public OpenEhrNewSimplifiedContribution(OpenEhrSimplifiedFormat format, IReadOnlyList<OpenEhrSimplifiedVersion> versions, OpenEhrUpdateAudit audit)
    {
        _ = OpenEhrSimplifiedComposition.MediaTypeOf(format);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(audit);
        OpenEhrSimplifiedVersion[] copy = [.. versions];
        if (copy.Length == 0 || copy.Contains(null))
        {
            throw new ArgumentException("A contribution needs at least one version and no null versions.", nameof(versions));
        }

        if (copy.Any(version => version.Data is { } data && data.Format != format))
        {
            throw new ArgumentException("Every version's data must be in the contribution's format.", nameof(versions));
        }

        Format = format;
        Versions = Array.AsReadOnly(copy);
        Audit = audit;
    }

    /// <summary>The format of every version's data, sent as the request's <c>Content-Type</c>.</summary>
    public OpenEhrSimplifiedFormat Format { get; }

    /// <summary>The checked versions: a read-only snapshot, so later changes to the list passed to the constructor do not reach it.</summary>
    public IReadOnlyList<OpenEhrSimplifiedVersion> Versions { get; }

    public OpenEhrUpdateAudit Audit { get; }

    /// <exception cref="ArgumentException">A delete's codes were changed after it was made; the parameter name is <c>contribution</c>.</exception>
    internal void WriteTo(Utf8JsonWriter writer)
        => ContributionJson.WriteContribution(writer, Versions, static (version, w) => version.WriteTo(w), Audit);
}
