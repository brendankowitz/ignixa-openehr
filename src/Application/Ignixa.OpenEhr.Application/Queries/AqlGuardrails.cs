// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// A snapshot of the AQL guardrails of <see cref="OpenEhrApplicationOptions"/>, applied by
/// <see cref="ExecuteAqlQueryHandler"/> to every executed query, ad-hoc or stored. Constructing it checks the pair of
/// options the setters cannot (a default <c>fetch</c> above the maximum <c>fetch</c> is a configuration error), and the
/// module resolves it when the container is built, so a bad pairing fails <c>Build()</c> rather than the first query.
/// </summary>
/// <remarks>
/// It is public only because the handler's constructor takes it; a host does not register its own. The limits named in the
/// problem texts are server configuration, not submitted values, so the texts may state them.
/// </remarks>
public sealed class AqlGuardrails
{
    /// <summary>Initializes a new instance of the <see cref="AqlGuardrails"/> class.</summary>
    /// <exception cref="InvalidOperationException">
    /// <see cref="OpenEhrApplicationOptions.AqlDefaultFetch"/> is above <see cref="OpenEhrApplicationOptions.AqlMaxFetch"/>:
    /// the default would be a request the maximum refuses.
    /// </exception>
    public AqlGuardrails(OpenEhrApplicationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.AqlDefaultFetch > options.AqlMaxFetch)
        {
            throw new InvalidOperationException(
                $"{nameof(OpenEhrApplicationOptions.AqlDefaultFetch)} must not exceed {nameof(OpenEhrApplicationOptions.AqlMaxFetch)}.");
        }

        DefaultFetch = options.AqlDefaultFetch;
        MaxFetch = options.AqlMaxFetch;
        MaxLimit = options.AqlMaxLimit;
    }

    /// <summary>Gets the <c>fetch</c> applied when a request has none and its query no <c>LIMIT</c>; null: none.</summary>
    public int? DefaultFetch { get; }

    /// <summary>Gets the largest <c>fetch</c> a request may ask for; null: no maximum.</summary>
    public int? MaxFetch { get; }

    /// <summary>Gets the largest <c>LIMIT</c> a query may state; null: no maximum.</summary>
    public int? MaxLimit { get; }

    /// <summary>
    /// Returns the fixed problem sentence when the request's <paramref name="fetch"/> or the <paramref name="query"/>'s
    /// <c>LIMIT</c> is above its maximum; null when the request is within the guardrails.
    /// </summary>
    public string? FindViolation(int? fetch, AqlQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (fetch > MaxFetch)
        {
            return string.Create(CultureInfo.InvariantCulture, $"fetch exceeds this server's maximum of {MaxFetch}.");
        }

        return query.Limit > MaxLimit
            ? string.Create(CultureInfo.InvariantCulture, $"The query's LIMIT exceeds this server's maximum of {MaxLimit}.")
            : null;
    }

    /// <summary>
    /// Returns the <c>fetch</c> a request runs with: <paramref name="fetch"/> when it has one; otherwise
    /// <see cref="DefaultFetch"/> unless the <paramref name="query"/> states its own <c>LIMIT</c>; otherwise null.
    /// </summary>
    public int? EffectiveFetch(int? fetch, AqlQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return fetch ?? (query.Limit is null ? DefaultFetch : null);
    }
}
