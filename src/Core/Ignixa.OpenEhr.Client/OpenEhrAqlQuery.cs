// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// An ad-hoc AQL query with its paging and parameters, validated on construction so a bad value never reaches the wire.
/// </summary>
public sealed class OpenEhrAqlQuery
{
    private static readonly string[] ReservedGetNames = ["q", "ehr_id", "offset", "fetch"];

    private readonly string? _ehrId;
    private readonly int? _offset;
    private readonly int? _fetch;
    private readonly IReadOnlyDictionary<string, object> _parameters = ReadOnlyDictionary<string, object>.Empty;

    /// <exception cref="ArgumentException"><paramref name="query"/> is null, empty or white space.</exception>
    public OpenEhrAqlQuery(string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        Query = query;
    }

    public string Query { get; }

    /// <summary>Restricts the query to one EHR; sent as the <c>openehr-ehr-id</c> header (POST) or <c>ehr_id</c> parameter (GET).</summary>
    /// <exception cref="ArgumentException">The value is empty or contains characters outside visible ASCII.</exception>
    public string? EhrId
    {
        get => _ehrId;
        init => _ehrId = value is null || HeaderText.IsVisible(value)
            ? value
            : throw new ArgumentException("The EHR id must be visible ASCII to travel in a header.", nameof(value));
    }

    public int? Offset
    {
        get => _offset;
        init
        {
            if (value is int offset)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(offset, nameof(value));
            }

            _offset = value;
        }
    }

    public int? Fetch
    {
        get => _fetch;
        init
        {
            if (value is int fetch)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(fetch, nameof(value));
            }

            _fetch = value;
        }
    }

    /// <summary>
    /// The <c>$name</c> parameter values, copied in the caller's order. Values must be <see cref="string"/>,
    /// <see cref="bool"/>, <see cref="int"/>, <see cref="long"/>, finite <see cref="double"/>, <see cref="decimal"/> or <see cref="Guid"/>.
    /// </summary>
    /// <exception cref="ArgumentException">A value is null or of another type, or a double is not finite.</exception>
    public IReadOnlyDictionary<string, object> Parameters
    {
        get => _parameters;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            var copy = new OrderedDictionary<string, object>(value.Count, StringComparer.Ordinal);
            foreach ((string name, object parameter) in value)
            {
                copy.Add(name, parameter is string or bool or int or long or decimal or Guid || parameter is double d && double.IsFinite(d)
                    ? parameter
                    : throw new ArgumentException($"Parameter '{name}' has an unsupported value; use a string, bool, int, long, finite double, decimal or Guid.", nameof(value)));
            }

            _parameters = new ReadOnlyDictionary<string, object>(copy);
        }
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
            foreach ((string name, object value) in Parameters)
            {
                writer.WritePropertyName(name);
                switch (value)
                {
                    case string s: writer.WriteStringValue(s); break;
                    case bool b: writer.WriteBooleanValue(b); break;
                    case int i: writer.WriteNumberValue(i); break;
                    case long l: writer.WriteNumberValue(l); break;
                    case double d: writer.WriteNumberValue(d); break;
                    case decimal m: writer.WriteNumberValue(m); break;
                    case Guid g: writer.WriteStringValue(g.ToString("D")); break;
                    default: throw new InvalidOperationException("Unreachable: parameters are validated on construction.");
                }
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    /// <summary>The escaped GET query string: <c>q</c>, <c>ehr_id</c>, <c>offset</c>, <c>fetch</c>, then each parameter.</summary>
    /// <exception cref="ArgumentException">A parameter is named like one of the reserved fields, which GET cannot carry apart.</exception>
    internal string ToQueryString()
    {
        var builder = new StringBuilder("?q=").Append(Uri.EscapeDataString(Query));
        Append(builder, "ehr_id", EhrId);
        Append(builder, "offset", Offset?.ToString(CultureInfo.InvariantCulture));
        Append(builder, "fetch", Fetch?.ToString(CultureInfo.InvariantCulture));
        foreach ((string name, object value) in Parameters)
        {
            if (ReservedGetNames.Contains(name, StringComparer.Ordinal))
            {
                throw new ArgumentException($"Parameter '{name}' collides with a reserved query field; send this query with POST.", "query");
            }

            Append(builder, name, value switch
            {
                bool b => b ? "true" : "false",
                double d => d.ToString("R", CultureInfo.InvariantCulture),
                Guid g => g.ToString("D"),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => (string)value,
            });
        }

        return builder.ToString();
    }

    private static void Append(StringBuilder builder, string name, string? value)
    {
        if (value is not null)
        {
            builder.Append('&').Append(Uri.EscapeDataString(name)).Append('=').Append(Uri.EscapeDataString(value));
        }
    }
}
