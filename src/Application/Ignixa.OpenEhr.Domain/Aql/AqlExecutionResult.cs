// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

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

    /// <summary>The store cannot execute the query; <paramref name="Reason"/> says why.</summary>
    public sealed record NotSupported(string Reason) : AqlExecutionResult;

    /// <summary>
    /// The store refused to run the query now for a transient capacity or admission reason; the same query may succeed
    /// later. It carries nothing derived from the caller (no query text, parameters or tenant data), so it can be
    /// reported with fixed text (the Api answers 503).
    /// </summary>
    public sealed record Busy : AqlExecutionResult;
}
