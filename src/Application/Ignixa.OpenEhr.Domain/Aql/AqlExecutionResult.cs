// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
    /// (and every row) are read-only copies of the lists given on construction.
    /// </summary>
    public sealed record Rows(IReadOnlyList<AqlResultColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Values)
        : AqlExecutionResult
    {
        /// <summary>Gets the result columns.</summary>
        public IReadOnlyList<AqlResultColumn> Columns { get; } = Array.AsReadOnly(Columns.ToArray());

        /// <summary>Gets the rows, one list of values per row.</summary>
        public IReadOnlyList<IReadOnlyList<object?>> Values { get; } =
            Array.AsReadOnly(Values.Select(IReadOnlyList<object?> (row) => Array.AsReadOnly(row.ToArray())).ToArray());
    }

    /// <summary>The store cannot execute the query; <paramref name="Reason"/> says why.</summary>
    public sealed record NotSupported(string Reason) : AqlExecutionResult;
}
