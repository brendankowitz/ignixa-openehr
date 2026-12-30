// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Domain.Aql;

/// <summary>The outcome of executing an AQL query.</summary>
public abstract record AqlExecutionResult
{
    // Closed hierarchy: only the nested records derive from this type.
    private AqlExecutionResult()
    {
    }

    /// <summary>
    /// The query ran: <paramref name="Values"/> holds one list per row, aligned with <paramref name="Columns"/>. Both
    /// (and every row) are immutable copies of the lists given on construction; no cast of them reaches mutable storage.
    /// </summary>
    public sealed record Rows(IReadOnlyList<AqlResultColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Values)
        : AqlExecutionResult
    {
        /// <summary>Gets the result columns.</summary>
        public IReadOnlyList<AqlResultColumn> Columns { get; } = Columns.ToImmutableArray();

        /// <summary>Gets the rows, one list of values per row.</summary>
        public IReadOnlyList<IReadOnlyList<object?>> Values { get; } =
            Values.Select(IReadOnlyList<object?> (row) => row.ToImmutableArray()).ToImmutableArray();
    }

    /// <summary>
    /// The store cannot execute the query; <paramref name="Reason"/> says why, for diagnostics. The reason may quote the
    /// query or its parameter values, so it is not meant for the caller; <see cref="Scope"/> says what is refused, and
    /// <see cref="ReasonCode"/> why in terms the caller may be told.
    /// </summary>
    public sealed record NotSupported(string Reason) : AqlExecutionResult
    {
        /// <summary>
        /// Gets what is refused: this query (<see cref="AqlNotSupportedScope.Query"/>, the default) or AQL execution as a
        /// whole (<see cref="AqlNotSupportedScope.Store"/>).
        /// </summary>
        public AqlNotSupportedScope Scope { get; init; } = AqlNotSupportedScope.Query;

        /// <summary>
        /// Gets the kind of construct or value refused, which the caller may be told;
        /// <see cref="AqlUnsupportedReason.Unspecified"/> by default.
        /// </summary>
        public AqlUnsupportedReason ReasonCode { get; init; }

        /// <summary>
        /// Gets the feature the refusal is about, or <see langword="null"/> when it is not about a feature: either the first
        /// (in <see cref="AqlFeature"/> order) feature the store does not support at all, or a supported one the query
        /// applies to something the store cannot use it on, such as ordering by a whole object.
        /// </summary>
        public AqlFeature? Feature { get; init; }

        /// <summary>
        /// Gets a value indicating whether <see cref="Feature"/> may be named to the caller; <see langword="false"/> by
        /// default, when it is for diagnostics like the reason.
        /// </summary>
        public bool IsFeaturePublic { get; init; }

        /// <summary>
        /// Gets a value indicating whether the query was refused because its result, or the number of rows it asks for, is
        /// above the store's configured limit. The same query with a smaller result can succeed.
        /// </summary>
        public bool IsResultLimit { get; init; }
    }

    /// <summary>
    /// The store refused to run the query now for a transient capacity or admission reason; the same query may succeed
    /// later. It carries nothing derived from the caller (no query text, parameters or tenant data), so it can be
    /// reported with fixed text (the Api answers 503).
    /// </summary>
    public sealed record Busy : AqlExecutionResult;

    /// <summary>
    /// The store stopped the query because it ran past the store's configured time limit; no rows are returned. A narrower
    /// query may finish, and the same query may on a less loaded store. Like <see cref="Busy"/> it carries nothing derived
    /// from the caller, so it can be reported with fixed text (the Api answers 503).
    /// </summary>
    public sealed record TimedOut : AqlExecutionResult;
}
