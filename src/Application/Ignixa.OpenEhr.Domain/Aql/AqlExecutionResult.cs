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

    /// <summary>The query ran: <paramref name="Values"/> holds one list per row, aligned with <paramref name="Columns"/>.</summary>
    public sealed record Rows(IReadOnlyList<AqlResultColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Values)
        : AqlExecutionResult;

    /// <summary>The store cannot execute the query; <paramref name="Reason"/> says why.</summary>
    public sealed record NotSupported(string Reason) : AqlExecutionResult;
}
