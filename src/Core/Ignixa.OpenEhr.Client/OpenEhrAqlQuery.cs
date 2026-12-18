// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// An ad-hoc AQL query with its paging and parameters, validated on construction so a bad value never reaches the wire.
/// </summary>
public sealed class OpenEhrAqlQuery
{
    private readonly string? _ehrId;
    private readonly int? _offset;
    private readonly int? _fetch;
    private readonly IReadOnlyDictionary<string, object> _parameters = AqlFields.NoParameters;

    /// <exception cref="ArgumentException"><paramref name="query"/> is null, empty or white space, or holds an unpaired surrogate.</exception>
    public OpenEhrAqlQuery(string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        Query = Utf8Text.RequireValid(query, nameof(query));
    }

    public string Query { get; }

    /// <summary>Restricts the query to one EHR; sent as the <c>openehr-ehr-id</c> header (POST) or <c>ehr_id</c> parameter (GET).</summary>
    /// <exception cref="ArgumentException">The value is empty or contains characters outside visible ASCII.</exception>
    public string? EhrId
    {
        get => _ehrId;
        init => _ehrId = AqlFields.CheckEhrId(value);
    }

    public int? Offset
    {
        get => _offset;
        init => _offset = AqlFields.CheckPaging(value);
    }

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

    /// <summary>Writes the POST body: <c>q</c>, then <c>offset</c>, <c>fetch</c> and <c>query_parameters</c> when set.</summary>
    internal void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("q", Query);
        if (Offset is int offset)
        {
            writer.WriteNumber("offset", offset);
        }

        if (Fetch is int fetch)
        {
            writer.WriteNumber("fetch", fetch);
        }

        if (Parameters.Count > 0)
        {
            writer.WriteStartObject("query_parameters");
            AqlFields.WriteParameters(writer, Parameters, "query");
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    /// <summary>The escaped GET query string: <c>q</c>, <c>ehr_id</c>, <c>offset</c>, <c>fetch</c>, then each parameter.</summary>
    /// <exception cref="ArgumentException">A parameter is named like one of the reserved fields, has an empty name, or has a name that differs from another's only by case; GET cannot carry these.</exception>
    internal string ToQueryString() => AqlFields.ToQueryString(Query, EhrId, Offset, Fetch, Parameters, "query");
}
