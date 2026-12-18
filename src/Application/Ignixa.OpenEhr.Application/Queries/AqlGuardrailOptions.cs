// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// The AQL guardrails, applied to every executed query, ad-hoc or stored (<see cref="AqlGuardrails"/>, a snapshot taken
/// when the container is built). Each limit is off (null) by default and validated when it is set. The module registers
/// one instance unless the host registered its own; the host does not bind it from configuration yet (the Web owner binds
/// it later), so until then every limit keeps its default.
/// </summary>
public sealed class AqlGuardrailOptions
{
    /// <summary>
    /// Gets or sets the <c>fetch</c> an AQL query runs with when the request gives none and the query has no
    /// <c>LIMIT</c>, so a bare <c>SELECT</c> cannot return every row; the RESULT_SET then reports it as the applied
    /// <c>fetch</c>. Default null: off, so such a query is unbounded (but still bound by the store's own limits). Must not
    /// exceed <see cref="MaxFetch"/> when both are set; the pair is checked when the container is built.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int? DefaultFetch
    {
        get;
        set
        {
            field = RequirePositive(value);
        }
    }

    /// <summary>
    /// Gets or sets the largest <c>fetch</c> an AQL request may ask for: a request above it is
    /// <see cref="OpenEhrProblem.Invalid"/> and nothing runs. A request with no <c>fetch</c> is not bounded by it, only by
    /// the query's <c>LIMIT</c> (see <see cref="MaxLimit"/>) or, for a query without one, by <see cref="DefaultFetch"/>.
    /// Default null: off.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int? MaxFetch
    {
        get;
        set
        {
            field = RequirePositive(value);
        }
    }

    /// <summary>
    /// Gets or sets the largest <c>LIMIT</c> an AQL query may state: a query with a larger one is
    /// <see cref="OpenEhrProblem.Invalid"/> and nothing runs. A query with no <c>LIMIT</c> is not affected (see
    /// <see cref="DefaultFetch"/>). Default null: off.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int? MaxLimit
    {
        get;
        set
        {
            field = RequirePositive(value);
        }
    }

    private static int? RequirePositive(int? value)
    {
        if (value is { } number)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number, nameof(value));
        }

        return value;
    }
}
