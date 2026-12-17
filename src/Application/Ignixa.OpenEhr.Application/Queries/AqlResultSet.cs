// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// The answer to <see cref="ExecuteAqlQuery"/>, written as a RESULT_SET by <see cref="AqlResultSetJson"/>.
/// <paramref name="Q"/> is the query text as received; <paramref name="Columns"/> and <paramref name="Rows"/> are the
/// executor's immutable lists, one row per list aligned with the columns, already sliced by the REST paging and never
/// truncated; <paramref name="Offset"/> is the REST <c>offset</c> as requested, and <paramref name="Fetch"/> is the
/// <c>fetch</c> the query ran with: the request's, or the configured default when the request and the query gave none
/// (null when neither applied); <paramref name="Created"/> is when the result was produced, in whole milliseconds.
/// <see cref="Name"/> is set only for the result of a stored query.
/// </summary>
public sealed record AqlResultSet(
    string Q,
    IReadOnlyList<AqlResultColumn> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    int? Offset,
    int? Fetch,
    DateTimeOffset Created)
{
    /// <summary>
    /// Gets the qualified name of the stored query this is the result of, as stored; null for an ad-hoc query. It is not
    /// a positional parameter so that the callers that build a result set keep compiling.
    /// </summary>
    public string? Name { get; init; }
}
