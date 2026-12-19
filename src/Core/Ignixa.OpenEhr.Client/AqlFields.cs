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
/// The fields every AQL execution request shares, ad-hoc or stored: the checks that keep a bad value off the wire, and the
/// JSON and query-string forms of the parameters. Argument exceptions name <c>value</c>, the setter's implicit parameter.
/// </summary>
internal static class AqlFields
{
    // The server compares query keys case-insensitively, so a parameter named like one of these is indistinguishable on GET
    // whatever its case.
    private static readonly string[] ReservedGetNames = ["q", "ehr_id", "offset", "fetch"];

    public static IReadOnlyDictionary<string, object> NoParameters { get; } = ReadOnlyDictionary<string, object>.Empty;

    /// <exception cref="ArgumentException">The value is empty or contains characters outside visible ASCII.</exception>
    public static string? CheckEhrId(string? value)
        => value is null || HeaderText.IsVisible(value)
            ? value
            : throw new ArgumentException("The EHR id must be visible ASCII to travel in a header.", nameof(value));

    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public static int? CheckPaging(int? value)
    {
        if (value is int paging)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(paging, nameof(value));
        }

        return value;
    }

    /// <summary>Copies <paramref name="value"/> in the caller's order, refusing a value the wire cannot carry unambiguously.</summary>
    /// <exception cref="ArgumentException">A value is null or of another type, or a double is not finite.</exception>
    public static IReadOnlyDictionary<string, object> CopyParameters(IReadOnlyDictionary<string, object> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var copy = new OrderedDictionary<string, object>(value.Count, StringComparer.Ordinal);
        foreach ((string name, object parameter) in value)
        {
            copy.Add(name, parameter is string or bool or int or long or decimal or Guid || parameter is double d && double.IsFinite(d)
                ? parameter
                : throw new ArgumentException("A parameter has an unsupported value; use a string, bool, int, long, finite double, decimal or Guid.", nameof(value)));
        }

        return new ReadOnlyDictionary<string, object>(copy);
    }

    /// <summary>
    /// Writes <c>"name": value</c> for each parameter into the object the writer is inside. Names stay case-sensitive: the server reads
    /// them as distinct JSON members, so <c>a</c> and <c>A</c> are two parameters here (unlike on GET).
    /// </summary>
    /// <param name="paramName">The argument the caller blames when a parameter has an empty name, which the server refuses, or a name or string value that is not valid Unicode.</param>
    /// <exception cref="ArgumentException">A parameter has an empty name, or a name or string value holds an unpaired surrogate (the writer would send U+FFFD).</exception>
    public static void WriteParameters(Utf8JsonWriter writer, IReadOnlyDictionary<string, object> parameters, string paramName)
    {
        foreach ((string name, object value) in parameters)
        {
            RequireName(name, paramName);
            writer.WritePropertyName(name);
            switch (value)
            {
                case string s: writer.WriteStringValue(Utf8Text.RequireValid(s, paramName)); break;
                case bool b: writer.WriteBooleanValue(b); break;
                case int i: writer.WriteNumberValue(i); break;
                case long l: writer.WriteNumberValue(l); break;
                case double d: writer.WriteNumberValue(d); break;
                case decimal m: writer.WriteNumberValue(m); break;
                case Guid g: writer.WriteStringValue(g.ToString("D")); break;
                default: throw new InvalidOperationException("Unreachable: parameters are validated on construction.");
            }
        }
    }

    /// <summary>
    /// The escaped GET query string, with its leading <c>?</c>, or empty when nothing is set: <c>q</c> (ad-hoc only),
    /// <c>ehr_id</c>, <c>offset</c>, <c>fetch</c>, then each parameter.
    /// </summary>
    /// <param name="paramName">The argument the caller blames when a parameter cannot be sent on GET.</param>
    /// <exception cref="ArgumentException">
    /// A parameter is named like one of the reserved fields, has an empty name, or has a name that differs from another's only by case.
    /// GET cannot carry the first and third apart (the server compares query keys case-insensitively and combines equal ones, which
    /// it refuses), and it refuses the second. A parameter name or string value holding an unpaired surrogate is refused too, because
    /// escaping would send U+FFFD. <paramref name="q"/> is checked by the ad-hoc query's constructor and <paramref name="ehrId"/> by
    /// <see cref="CheckEhrId"/>.
    /// </exception>
    public static string ToQueryString(string? q, string? ehrId, int? offset, int? fetch, IReadOnlyDictionary<string, object> parameters, string paramName)
    {
        var builder = new StringBuilder();
        Append(builder, "q", q);
        Append(builder, "ehr_id", ehrId);
        Append(builder, "offset", offset?.ToString(CultureInfo.InvariantCulture));
        Append(builder, "fetch", fetch?.ToString(CultureInfo.InvariantCulture));
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, object value) in parameters)
        {
            RequireName(name, paramName);
            if (ReservedGetNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException("A parameter is named like a reserved query field (q, ehr_id, offset or fetch, in any case); send this request with POST.", paramName);
            }

            if (!seen.Add(name))
            {
                throw new ArgumentException("Two parameters have names that differ only by case, which GET cannot carry apart; send this request with POST.", paramName);
            }

            Append(builder, name, value switch
            {
                bool b => b ? "true" : "false",
                double d => d.ToString("R", CultureInfo.InvariantCulture),
                Guid g => g.ToString("D"),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => Utf8Text.RequireValid((string)value, paramName),
            });
        }

        if (builder.Length > 0)
        {
            builder[0] = '?';
        }

        return builder.ToString();
    }

    private static void RequireName(string name, string paramName)
    {
        if (name.Length == 0)
        {
            throw new ArgumentException("A parameter has an empty name, which the server refuses.", paramName);
        }

        Utf8Text.RequireValid(name, paramName);
    }

    private static void Append(StringBuilder builder, string name, string? value)
    {
        if (value is not null)
        {
            builder.Append('&').Append(Uri.EscapeDataString(name)).Append('=').Append(Uri.EscapeDataString(value));
        }
    }
}
