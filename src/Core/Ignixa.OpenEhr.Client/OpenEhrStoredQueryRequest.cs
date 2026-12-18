// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The execution of a stored query with its paging and parameters, validated on construction so a bad value never reaches
/// the wire. There is no query text: the server runs the stored one.
/// </summary>
public sealed class OpenEhrStoredQueryRequest
{
    private readonly string? _version;
    private readonly string? _ehrId;
    private readonly int? _offset;
    private readonly int? _fetch;
    private readonly IReadOnlyDictionary<string, object> _parameters = AqlFields.NoParameters;

    /// <param name="qualifiedName">The stored query's name, sent as one path segment.</param>
    /// <exception cref="ArgumentException"><paramref name="qualifiedName"/> is null, blank, <c>.</c>, <c>..</c> or holds an unpaired surrogate.</exception>
    public OpenEhrStoredQueryRequest(string qualifiedName)
    {
        PathSegment.EscapeNonBlank(qualifiedName, nameof(qualifiedName));
        QualifiedName = qualifiedName;
    }

    /// <summary>The stored query's qualified name, as given to the constructor.</summary>
    public string QualifiedName { get; }

    /// <summary>A full or partial version (<c>1</c>, <c>1.2</c>); the server resolves a partial one to the highest match. Null runs the latest.</summary>
    /// <exception cref="ArgumentException">The value is blank, <c>.</c>, <c>..</c> or holds an unpaired surrogate.</exception>
    public string? Version
    {
        get => _version;
        init
        {
            if (value is not null)
            {
                PathSegment.EscapeNonBlank(value, nameof(value));
            }

            _version = value;
        }
    }

    /// <summary>Restricts the query to one EHR; sent as the <c>openehr-ehr-id</c> header (POST) or <c>ehr_id</c> parameter (GET).</summary>
    /// <exception cref="ArgumentException">The value is empty or contains characters outside visible ASCII.</exception>
    public string? EhrId
    {
        get => _ehrId;
        init => _ehrId = AqlFields.CheckEhrId(value);
    }

    /// <summary>Rows to skip. Optional on GET; POST sends 0 when unset, which is the same as none.</summary>
    public int? Offset
    {
        get => _offset;
        init => _offset = AqlFields.CheckPaging(value);
    }

    /// <summary>Most rows to return. Optional on GET; the server requires it on POST, which refuses a request without it.</summary>
    public int? Fetch
    {
        get => _fetch;
        init => _fetch = AqlFields.CheckPaging(value);
    }

    /// <summary>
    /// The <c>$name</c> parameter values, copied in the caller's order. Values must be <see cref="string"/>,
    /// <see cref="bool"/>, <see cref="int"/>, <see cref="long"/>, finite <see cref="double"/>, <see cref="decimal"/> or <see cref="Guid"/>.
    /// </summary>
    /// <exception cref="ArgumentException">A value is null or of another type, or a double is not finite.</exception>
    public IReadOnlyDictionary<string, object> Parameters
    {
        get => _parameters;
        init => _parameters = AqlFields.CopyParameters(value);
    }

    /// <summary>
    /// The route under the openEHR base: <c>query/{name}</c>, then <c>/{version}</c> when set. The server reserves the name
    /// <c>aql</c> (any case) for ad-hoc queries and routes <c>query/aql</c> there, so that name is refused without a version.
    /// </summary>
    /// <exception cref="ArgumentException">The name is <c>aql</c> and there is no <see cref="Version"/>.</exception>
    internal string ToPath()
    {
        if (Version is null && string.Equals(QualifiedName, "aql", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A stored query named 'aql' needs a Version: without one the route is the ad-hoc query endpoint.", "request");
        }

        return "query/" + Uri.EscapeDataString(QualifiedName) + (Version is null ? string.Empty : "/" + Uri.EscapeDataString(Version));
    }

    /// <summary>
    /// Writes the POST body. The server requires <c>offset</c>, <c>fetch</c> and <c>query_parameters</c>, all non-null, and no
    /// <c>q</c>; an unset <see cref="Offset"/> is sent as 0 and no parameters as <c>{}</c>.
    /// </summary>
    /// <exception cref="ArgumentException"><see cref="Fetch"/> is not set.</exception>
    internal void WriteTo(Utf8JsonWriter writer)
    {
        int fetch = RequireFetch();
        writer.WriteStartObject();
        writer.WriteNumber("offset", Offset ?? 0);
        writer.WriteNumber("fetch", fetch);
        writer.WriteStartObject("query_parameters");
        AqlFields.WriteParameters(writer, Parameters, "request");
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private int RequireFetch()
        => Fetch ?? throw new ArgumentException("POST requires Fetch, which the server cannot default; set it or use GET.", "request");

    /// <summary>The escaped GET query string, or empty: <c>ehr_id</c>, <c>offset</c>, <c>fetch</c>, then each parameter; never <c>q</c>.</summary>
    /// <exception cref="ArgumentException">A parameter is named like one of the reserved fields, has an empty name, or has a name that differs from another's only by case; GET cannot carry these.</exception>
    internal string ToQueryString() => AqlFields.ToQueryString(null, EhrId, Offset, Fetch, Parameters, "request");
}
