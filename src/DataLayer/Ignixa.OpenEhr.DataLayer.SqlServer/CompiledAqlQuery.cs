// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>What a result column reads from the result set and how the materializer converts it.</summary>
internal enum AqlProjectionKind
{
    /// <summary>Two columns: the value text and its JSON type code (null when absent).</summary>
    Scalar,

    /// <summary>
    /// The two columns of <see cref="Scalar"/> for a whole RM object: its canonical JSON text as stored, then its JSON
    /// type code. A null or 0 code is an absent object and 5 a present one. Any other code, or a present object whose
    /// text is null, is invalid stored data and never a missing value.
    /// </summary>
    CanonicalObject,

    /// <summary>One <c>bigint</c> column.</summary>
    Count,

    /// <summary>
    /// Seven columns: the numeric, text-key and instant-key extremes, then the counts of numbers, strings, instants
    /// and other values.
    /// </summary>
    MinMax,

    /// <summary>
    /// One column holding a SELECT literal as its bound parameter: <c>nvarchar</c> (null for NULL), <c>bigint</c>,
    /// <c>decimal(38,18)</c> or <c>bit</c>.
    /// </summary>
    Literal,

    /// <summary>
    /// Four columns: the sum of the numbers' integer parts as <c>decimal(38,0)</c>, the sum of their fractions as
    /// <c>decimal(38,18)</c>, then the counts of numbers and of other values. Read as their exact total.
    /// </summary>
    Sum,

    /// <summary>The four columns of <see cref="Sum"/>, read as the exact quotient of the total by the count of numbers.</summary>
    Average,
}

/// <summary>One selected column's reader layout; <see cref="Function"/> names the aggregate in messages.</summary>
internal sealed record AqlProjection(AqlProjectionKind Kind, string Function);

/// <summary>
/// A compiled AQL query: one SQL statement whose text holds only fixed tokens and generated aliases, with every
/// value, including the tenant, bound as a parameter.
/// </summary>
internal sealed record CompiledAqlQuery(
    string Sql,
    IReadOnlyList<SqlParameter> Parameters,
    IReadOnlyList<AqlResultColumn> Columns,
    IReadOnlyList<AqlProjection> Projections,
    bool IsAggregate)
{
    /// <summary>The original statement and bindings, only when this query has a snapshot-only alternative.</summary>
    internal CompiledAqlQuery? JsonControl { get; init; }
}
