// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Queries;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// An ad-hoc AQL request read into what <see cref="ExecuteAqlQuery"/> takes (ITS-REST 1.1.0, specifications-ITS-REST
/// commit <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>query-validation.openapi.yaml</c>, operation
/// <c>query_execute_adhoc_query</c>), within the bounds of <see cref="OpenEhrAqlOptions"/>. Only
/// <see cref="FromQueryString"/> creates one. Every refusal is <see cref="OpenEhrProblem.Invalid"/> with one fixed
/// sentence that names the field and the bound, never a value or a client's parameter name.
/// </summary>
internal sealed class AqlQueryRequest
{
    /// <summary>The request header the spec offers as an alternative to the <c>ehr_id</c> query parameter.</summary>
    public const string EhrIdHeader = "openehr-ehr-id";

    private const string QName = "q";
    private const string OffsetName = "offset";
    private const string FetchName = "fetch";
    private const string EhrIdName = "ehr_id";

    // The query string keys that are not query parameters; compared as the query collection compares its keys.
    private static readonly string[] ReservedKeys = [QName, OffsetName, FetchName, EhrIdName];

    private AqlQueryRequest(string q, IReadOnlyDictionary<string, object?> parameters, int? offset, int? fetch)
    {
        Q = q;
        Parameters = parameters;
        Offset = offset;
        Fetch = fetch;
    }

    /// <summary>Gets the query text.</summary>
    public string Q { get; }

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
    /// <c>explode: true</c>). Each key at most once. The number of keys is checked before any key is read.
    /// </summary>
    public static OpenEhrResult<AqlQueryRequest> FromQueryString(IQueryCollection query, OpenEhrAqlOptions options)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(options);

        if (query.Count > options.MaxQueryParameters + ReservedKeys.Length)
        {
            return TooManyParameters(options);
        }

        if (Single(query, QName, out string? q) is { } qProblem)
        {
            return qProblem;
        }

        if (QueryText(q, options) is { } textProblem)
        {
            return textProblem;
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
                return Invalid("A query parameter has no name.");
            }

            if (values.Count != 1)
            {
                return Invalid("A query parameter is given more than once.");
            }

            if (AddParameter(parameters, name, values[0] ?? string.Empty, options) is { } parameterProblem)
            {
                return parameterProblem;
            }
        }

        return new AqlQueryRequest(q!, parameters, offset, fetch);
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
            return Invalid("q is required.");
        }

        return q.Length > options.MaxQueryLength
            ? Invalid(string.Create(CultureInfo.InvariantCulture, $"q is longer than {options.MaxQueryLength} characters."))
            : null;
    }

    // ASCII digits only: no sign, no whitespace, no fraction or exponent. A negative value is refused here, before the
    // handler, so offset and fetch have one answer whatever their spelling.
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

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
        {
            return NotPaging(name);
        }

        value = number;
        return null;
    }

    private static OpenEhrProblem.Invalid NotPaging(string name) => Invalid($"{name} must be a non-negative integer.");

    private static OpenEhrProblem.Invalid? AddParameter(
        Dictionary<string, object?> parameters, string name, object? value, OpenEhrAqlOptions options)
    {
        if (parameters.Count == options.MaxQueryParameters)
        {
            return TooManyParameters(options);
        }

        if (value is string text && text.Length > options.MaxQueryParameterValueLength)
        {
            return Invalid(string.Create(
                CultureInfo.InvariantCulture,
                $"A query_parameters value is longer than {options.MaxQueryParameterValueLength} characters."));
        }

        parameters.Add(name, value);
        return null;
    }

    private static OpenEhrProblem.Invalid TooManyParameters(OpenEhrAqlOptions options) =>
        Invalid(string.Create(CultureInfo.InvariantCulture, $"query_parameters has more than {options.MaxQueryParameters} items."));

    private static string GivenMoreThanOnce(string name) => $"{name} is given more than once.";

    private static OpenEhrProblem.Invalid Invalid(string error) => new([error]);
}
