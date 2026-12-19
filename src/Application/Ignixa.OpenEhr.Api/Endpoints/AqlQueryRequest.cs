// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Unicode;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Queries;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// An AQL execution request read into what <see cref="ExecuteAqlQuery"/> or <see cref="ExecuteStoredQuery"/> takes
/// (ITS-REST 1.1.0, specifications-ITS-REST
/// commit <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>query-validation.openapi.yaml</c>, operations
/// <c>query_execute_adhoc_query</c> and <c>query_execute_adhoc_query_body</c>), within the bounds of
/// <see cref="OpenEhrAqlOptions"/>. Only <see cref="FromQueryString"/> and <see cref="FromBody"/> create one. Every
/// refusal is <see cref="OpenEhrProblem.Invalid"/> with one fixed sentence that names the field and the bound, never a
/// value or a client's parameter name.
/// </summary>
internal sealed class AqlQueryRequest
{
    /// <summary>The request header the spec offers as an alternative to the <c>ehr_id</c> query parameter.</summary>
    public const string EhrIdHeader = "openehr-ehr-id";

    private const string QName = "q";
    private const string OffsetName = "offset";
    private const string FetchName = "fetch";
    private const string EhrIdName = "ehr_id";
    private const string QueryParametersName = "query_parameters";
    private const string NotJsonObject = "The request body is not a JSON object.";
    private const string UnknownAttribute = "The request body has an attribute other than q, offset, fetch and query_parameters.";
    private const string UnknownStoredAttribute = "The request body has an attribute other than offset, fetch and query_parameters.";
    private const string NoParameterName = "A query parameter has no name.";
    private const int MaxPagingDigits = 10;

    // The query string keys that are not query parameters; compared as the query collection compares its keys.
    private static readonly string[] ReservedKeys = [QName, OffsetName, FetchName, EhrIdName];

    // The attributes of AdhocQueryExecute, compared ordinally as JSON names are. ehr_id is not one of them: the spec
    // gives it to every query request as a query parameter or a header (see ReadEhrId).
    private static readonly string[] BodyAttributes = [QName, OffsetName, FetchName, QueryParametersName];

    private AqlQueryRequest(string? q, IReadOnlyDictionary<string, object?> parameters, int? offset, int? fetch)
    {
        Q = q;
        Parameters = parameters;
        Offset = offset;
        Fetch = fetch;
    }

    /// <summary>Gets the query text, absent for stored execution.</summary>
    public string? Q { get; }

    /// <summary>Gets the values bound to the query's parameters, by name (ordinal).</summary>
    public IReadOnlyDictionary<string, object?> Parameters { get; }

    /// <summary>Gets the REST <c>offset</c>, or null when none was given.</summary>
    public int? Offset { get; }

    /// <summary>Gets the REST <c>fetch</c>, or null when none was given.</summary>
    public int? Fetch { get; }

    /// <summary>
    /// Reads a <c>GET /query/aql</c> query string: <c>q</c> (required), <c>offset</c> and <c>fetch</c> (non-negative
    /// integers in ASCII digits), and every other key but <c>ehr_id</c> (see <see cref="ReadEhrId"/>) as a query
    /// parameter whose value is the string given (the spec's <c>query_parameters</c>, <c>style: form</c>,
    /// <c>explode: true</c>). Each key at most once. The number of query-parameter keys is checked before any key is
    /// interpreted; the collection itself is parsed by the transport first, so a <c>GET</c> is bounded before then only
    /// by the server's request-line limit. A stored request follows the same rules but refuses <c>q</c>.
    /// </summary>
    public static OpenEhrResult<AqlQueryRequest> FromQueryString(IQueryCollection query, OpenEhrAqlOptions options, bool stored = false)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(options);

        if (HasTooManyQueryParameters(query, options.MaxQueryParameters))
        {
            return TooManyParameters(options);
        }

        string? q = null;
        OpenEhrProblem.Invalid? queryProblem = stored
            ? CheckStoredQueryString(query)
            : Single(query, QName, out q) ?? QueryText(q, options);
        if (queryProblem is not null)
        {
            return queryProblem;
        }

        if (ReadPaging(query, OffsetName, out int? offset) is { } offsetProblem)
        {
            return offsetProblem;
        }

        if (ReadPaging(query, FetchName, out int? fetch) is { } fetchProblem)
        {
            return fetchProblem;
        }

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        foreach ((string name, StringValues values) in query)
        {
            if (ReservedKeys.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.Length == 0)
            {
                return Invalid(NoParameterName);
            }

            if (values.Count != 1)
            {
                return Invalid("A query parameter is given more than once.");
            }

            // The key count was checked before this loop, so only the value's length is left to check.
            string value = values[0] ?? string.Empty;
            if (value.Length > options.MaxQueryParameterValueLength)
            {
                return QueryParameterValueTooLong(options);
            }

            parameters.Add(name, value);
        }

        return new AqlQueryRequest(q, parameters, offset, fetch);
    }

    /// <summary>
    /// Reads a <c>POST /query/aql</c> body, the spec's <c>AdhocQueryExecute</c>: a JSON object with only <c>q</c>
    /// (required, a string), <c>offset</c> and <c>fetch</c> (non-negative 32-bit integers) and <c>query_parameters</c>
    /// (an object), each at most once, <c>null</c> being absent. A parameter's value is a string, a number, a Boolean or
    /// <c>null</c>; a number is passed as its <see cref="JsonElement"/>, so the executor reads its exact lexeme rather
    /// than a rounded binary or decimal value. A name or string is bounded by its decoded length, never its escaped form,
    /// and refused over its bound without being built; <c>query_parameters</c> is counted before each parameter is
    /// decoded. The body is read with one forward pass of <see cref="Utf8JsonReader"/>,
    /// which stops at the first problem: malformed JSON, another root kind, trailing content, or a name or string that
    /// is not valid UTF-8 or escapes a lone surrogate is <c>The request body is not a JSON object.</c> A stored request
    /// uses the spec's <c>Query</c> schema: it refuses <c>q</c> and requires the other three attributes, none null.
    /// </summary>
    public static OpenEhrResult<AqlQueryRequest> FromBody(ReadOnlySpan<byte> body, OpenEhrAqlOptions options, bool stored = false)
    {
        ArgumentNullException.ThrowIfNull(options);

        var reader = new Utf8JsonReader(body);
        try
        {
            return ReadBody(ref reader, options, stored);
        }
        catch (JsonException)
        {
            return Invalid(NotJsonObject);
        }
    }

    /// <summary>
    /// Reads the EHR a query is scoped to: the <c>ehr_id</c> query parameter or the <see cref="EhrIdHeader"/> header,
    /// given at most once between them, as a UUID in its canonical form (<see cref="EhrRouteParameters.TryParseUuid"/>);
    /// null when neither is given. Returns the problem, or null when it was read.
    /// </summary>
    public static OpenEhrProblem? ReadEhrId(HttpRequest request, out Guid? ehrId)
    {
        ArgumentNullException.ThrowIfNull(request);

        ehrId = null;
        bool inQuery = request.Query.TryGetValue(EhrIdName, out StringValues fromQuery);
        bool inHeader = request.Headers.TryGetValue(EhrIdHeader, out StringValues fromHeader);
        if (!inQuery && !inHeader)
        {
            return null;
        }

        StringValues values = inQuery ? fromQuery : fromHeader;
        if ((inQuery && inHeader) || values.Count != 1)
        {
            return Invalid(GivenMoreThanOnce(EhrIdName));
        }

        OpenEhrResult<Guid> uuid = EhrRouteParameters.Uuid(values[0] ?? string.Empty, EhrIdName);
        if (!uuid.IsSuccess)
        {
            return uuid.Problem;
        }

        ehrId = uuid.Value;
        return null;
    }

    internal static OpenEhrProblem.Invalid? CheckStoredQueryString(IQueryCollection query) =>
        query.ContainsKey(QName) ? Invalid("q is not accepted for stored queries.") : null;

    internal static OpenEhrProblem.Invalid QueryTooLong(OpenEhrAqlOptions options) =>
        Invalid(string.Create(CultureInfo.InvariantCulture, $"q is longer than {options.MaxQueryLength} characters."));

    private static OpenEhrResult<AqlQueryRequest> ReadBody(ref Utf8JsonReader reader, OpenEhrAqlOptions options, bool stored)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return Invalid(NotJsonObject);
        }

        string? q = null;
        int? offset = null;
        int? fetch = null;
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        HashSet<string> seen = new(StringComparer.Ordinal);
        string unknownAttribute = stored ? UnknownStoredAttribute : UnknownAttribute;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            // A name longer than every attribute's is none of them, so it is never decoded whole.
            if (!TryDecode(ref reader, QueryParametersName.Length, out string? name, out bool tooLong))
            {
                return Invalid(tooLong ? unknownAttribute : NotJsonObject);
            }

            if (!BodyAttributes.Contains(name, StringComparer.Ordinal) || (stored && name == QName))
            {
                return Invalid(unknownAttribute);
            }

            if (!seen.Add(name))
            {
                return Invalid("The request body has an attribute more than once.");
            }

            reader.Read();
            if (reader.TokenType == JsonTokenType.Null)
            {
                if (stored)
                {
                    return Required(name);
                }

                continue;
            }

            OpenEhrProblem.Invalid? problem = name switch
            {
                QName => ReadQueryText(ref reader, options, out q),
                OffsetName => ReadPaging(ref reader, name, out offset),
                FetchName => ReadPaging(ref reader, name, out fetch),
                QueryParametersName => ReadParameters(ref reader, parameters, options),
                _ => throw new UnreachableException(),
            };
            if (problem is not null)
            {
                return problem;
            }
        }

        // The loop ends at the root's end; anything after it but whitespace is not one JSON object (the reader throws).
        if (reader.Read())
        {
            return Invalid(NotJsonObject);
        }

        if (stored)
        {
            if (offset is null)
            {
                return Required(OffsetName);
            }

            if (fetch is null)
            {
                return Required(FetchName);
            }

            if (!seen.Contains(QueryParametersName))
            {
                return Required(QueryParametersName);
            }
        }
        else if (QueryText(q, options) is { } textProblem)
        {
            return textProblem;
        }

        return new AqlQueryRequest(q, parameters, offset, fetch);
    }

    private static OpenEhrProblem.Invalid? ReadQueryText(ref Utf8JsonReader reader, OpenEhrAqlOptions options, out string? q)
    {
        q = null;
        if (reader.TokenType != JsonTokenType.String)
        {
            return Invalid("q must be a string.");
        }

        if (!TryDecode(ref reader, options.MaxQueryLength, out q, out bool tooLong))
        {
            return tooLong ? QueryTooLong(options) : Invalid(NotJsonObject);
        }

        return QueryText(q, options);
    }

    private static OpenEhrProblem.Invalid? ReadPaging(ref Utf8JsonReader reader, string name, out int? value)
    {
        value = null;
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int number) || number < 0)
        {
            return NotPaging(name);
        }

        value = number;
        return null;
    }

    private static OpenEhrProblem.Invalid? ReadParameters(
        ref Utf8JsonReader reader, Dictionary<string, object?> parameters, OpenEhrAqlOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            return Invalid("query_parameters must be a JSON object.");
        }

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            // Counted before the parameter is decoded: one over the bound is refused without reading its name or value.
            if (parameters.Count == options.MaxQueryParameters)
            {
                return TooManyParameters(options);
            }

            // A name is bounded only by the body: the options bound the number of parameters and their values.
            if (!TryDecode(ref reader, int.MaxValue, out string? name, out _))
            {
                return Invalid(NotJsonObject);
            }

            if (name.Length == 0)
            {
                return Invalid(NoParameterName);
            }

            if (parameters.ContainsKey(name))
            {
                return Invalid("query_parameters has a name more than once.");
            }

            reader.Read();
            object? value;
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    if (!TryDecode(ref reader, options.MaxQueryParameterValueLength, out string? text, out bool tooLong))
                    {
                        return tooLong ? QueryParameterValueTooLong(options) : Invalid(NotJsonObject);
                    }

                    value = text;
                    break;
                case JsonTokenType.Number:
                    if (reader.ValueSpan.Length > options.MaxQueryParameterValueLength)
                    {
                        return QueryParameterValueTooLong(options);
                    }

                    value = JsonElement.ParseValue(ref reader);
                    break;
                case JsonTokenType.True or JsonTokenType.False:
                    value = reader.GetBoolean();
                    break;
                case JsonTokenType.Null:
                    value = null;
                    break;
                default:
                    return Invalid("A query_parameters value must be a string, number, boolean or null.");
            }

            parameters.Add(name, value);
        }

        return null;
    }

    // Decodes the name or string token the reader is on when it has at most maxLength UTF-16 characters, never building
    // a longer string; tooLong tells a value over the bound from one that is not UTF-8 or escapes a lone surrogate (the
    // reader throws InvalidOperationException decoding those). No byte of the token decodes to more than one character,
    // so a token of at most maxLength bytes is decoded as it is. A longer one is measured without being decoded (the
    // reader's CopyString would unescape it whole into a buffer of its raw length first), after a UTF-8 check, so a value
    // both too long and undecodable is undecodable, as it was when every value was decoded whole. The reader reads one
    // contiguous body, so the token is never a sequence.
    private static bool TryDecode(
        ref Utf8JsonReader reader, int maxLength, [NotNullWhen(true)] out string? text, out bool tooLong)
    {
        Debug.Assert(!reader.HasValueSequence, "The reader reads one contiguous body.");
        text = null;
        tooLong = false;
        ReadOnlySpan<byte> raw = reader.ValueSpan;
        if (raw.Length > maxLength)
        {
            if (!Utf8.IsValid(raw) || !TryMeasureUtf16Length(raw, out int length))
            {
                return false;
            }

            if (length > maxLength)
            {
                tooLong = true;
                return false;
            }
        }

        try
        {
            text = reader.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        // Holds whenever the measure agrees with the reader; checked so the bound never rests on that agreement alone.
        if (text.Length > maxLength)
        {
            text = null;
            tooLong = true;
            return false;
        }

        return true;
    }

    // The UTF-16 length the bytes of a name or string token decode to, without decoding them. The bytes are valid UTF-8
    // (the caller checks) and their escapes well formed (Utf8JsonReader.Read checks). A UTF-8 sequence is one character,
    // or two for a four-byte one. An escape is one character, but an escaped surrogate must be a high one followed at
    // once by an escaped low one, which is two: false otherwise, the rule the reader applies when it unescapes.
    private static bool TryMeasureUtf16Length(ReadOnlySpan<byte> raw, out int length)
    {
        length = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            byte current = raw[i];
            if (current != (byte)'\\')
            {
                length += (current & 0xC0) == 0x80 ? 0 : current >= 0xF0 ? 2 : 1;
                continue;
            }

            if (raw[++i] != (byte)'u')
            {
                length++;
                continue;
            }

            // i is on the u; the four hex digits follow it.
            int scalar = Hex(raw.Slice(i + 1, 4));
            i += 4;
            if (scalar is < 0xD800 or > 0xDFFF)
            {
                length++;
                continue;
            }

            if (scalar >= 0xDC00
                || raw.Length < i + 7
                || raw[i + 1] != (byte)'\\'
                || raw[i + 2] != (byte)'u'
                || Hex(raw.Slice(i + 3, 4)) is < 0xDC00 or > 0xDFFF)
            {
                return false;
            }

            i += 6;
            length += 2;
        }

        return true;
    }

    private static int Hex(ReadOnlySpan<byte> digits) =>
        int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private static OpenEhrProblem.Invalid? Single(IQueryCollection query, string key, out string? value)
    {
        value = null;
        if (!query.TryGetValue(key, out StringValues values))
        {
            return null;
        }

        if (values.Count != 1)
        {
            return Invalid(GivenMoreThanOnce(key));
        }

        value = values[0];
        return null;
    }

    private static OpenEhrProblem.Invalid? QueryText(string? q, OpenEhrAqlOptions options)
    {
        if (string.IsNullOrEmpty(q))
        {
            return Required(QName);
        }

        return q.Length > options.MaxQueryLength ? QueryTooLong(options) : null;
    }

    private static OpenEhrProblem.Invalid Required(string name) => Invalid($"{name} is required.");

    // One to ten ASCII digits (int.MaxValue has ten): no sign, whitespace, fraction or exponent. The layout is checked
    // first because int.TryParse, even with NumberStyles.None, ignores trailing NULs. A negative value is refused here,
    // before the handler, so offset and fetch have one answer whatever their spelling.
    private static OpenEhrProblem.Invalid? ReadPaging(IQueryCollection query, string name, out int? value)
    {
        value = null;
        if (Single(query, name, out string? text) is { } problem)
        {
            return problem;
        }

        if (text is null)
        {
            return null;
        }

        if (text.Length is 0 or > MaxPagingDigits
            || text.AsSpan().ContainsAnyExceptInRange('0', '9')
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
        {
            return NotPaging(name);
        }

        value = number;
        return null;
    }

    private static OpenEhrProblem.Invalid NotPaging(string name) => Invalid($"{name} must be a non-negative integer.");

    private static OpenEhrProblem.Invalid TooManyParameters(OpenEhrAqlOptions options) =>
        Invalid(string.Create(CultureInfo.InvariantCulture, $"query_parameters has more than {options.MaxQueryParameters} items."));

    private static OpenEhrProblem.Invalid QueryParameterValueTooLong(OpenEhrAqlOptions options) =>
        Invalid(string.Create(
            CultureInfo.InvariantCulture,
            $"A query_parameters value is longer than {options.MaxQueryParameterValueLength} characters."));

    private static string GivenMoreThanOnce(string name) => $"{name} is given more than once.";

    private static bool HasTooManyQueryParameters(IQueryCollection query, int maximum)
    {
        int count = 0;
        foreach (string key in query.Keys)
        {
            if (!ReservedKeys.Contains(key, StringComparer.OrdinalIgnoreCase) && ++count > maximum)
            {
                return true;
            }
        }

        return false;
    }

    private static OpenEhrProblem.Invalid Invalid(string error) => new([error]);
}
