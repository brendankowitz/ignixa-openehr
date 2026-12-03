// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A parsed AQL statement. <see cref="From"/> is a single root class expression; <see cref="Offset"/> requires
/// <see cref="Limit"/>; <see cref="Limit"/> is at least 1 and <see cref="Offset"/> at least 0.
/// </summary>
public sealed class AqlQuery : AqlNode
{
    public AqlQuery(
        AqlSelect select,
        AqlClassExpression from,
        AqlCondition? where,
        ImmutableArray<AqlOrderBy> orderBy,
        int? limit,
        int? offset,
        AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(select);
        ArgumentNullException.ThrowIfNull(from);
        if (orderBy.IsDefault)
        {
            throw new ArgumentException("ORDER BY must be initialized; use an empty array for none.", nameof(orderBy));
        }

        if (limit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "LIMIT is at least 1.");
        }

        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "OFFSET is at least 0.");
        }

        if (offset is not null && limit is null)
        {
            throw new ArgumentException("OFFSET requires LIMIT.", nameof(offset));
        }

        Select = select;
        From = from;
        Where = where;
        OrderBy = orderBy;
        Limit = limit;
        Offset = offset;
    }

    public AqlSelect Select { get; }

    public AqlClassExpression From { get; }

    public AqlCondition? Where { get; }

    public ImmutableArray<AqlOrderBy> OrderBy { get; }

    public int? Limit { get; }

    public int? Offset { get; }

    /// <summary>Returns a copy with a replaced FROM root; used to bind an implicit EHR id.</summary>
    public AqlQuery WithFrom(AqlClassExpression from) =>
        new AqlQuery(Select, from, Where, OrderBy, Limit, Offset, Position);
}
