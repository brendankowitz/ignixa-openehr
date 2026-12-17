// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A parsed AQL statement. <see cref="From"/> is a single root class expression; <see cref="Offset"/> requires
/// <see cref="Limit"/>; <see cref="Limit"/> is at least 1 and <see cref="Offset"/> at least 0; a SELECT
/// <see cref="AqlSelect.Top"/> excludes <see cref="Limit"/>. Immutable and thread-safe; <see cref="Features"/> may be
/// computed more than once under a race, always to an equal set.
/// </summary>
public sealed class AqlQuery : AqlNode
{
    private ImmutableHashSet<AqlFeature>? _features;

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

        if (limit is not null && select.Top is not null)
        {
            throw new ArgumentException("TOP cannot be combined with LIMIT.", nameof(limit));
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

    /// <summary>
    /// The constructs this query uses, found structurally from the whole tree (including a FROM replaced by
    /// <see cref="WithFrom"/>), so a consumer can allow-list what it translates. Computed once on first read without
    /// recursion, so it is safe on trees of any depth, including those built directly rather than parsed.
    /// </summary>
    public ImmutableHashSet<AqlFeature> Features => _features ??= AqlFeatureScanner.Scan(this);

    /// <summary>Returns a copy with a replaced FROM root; used to bind an implicit EHR id.</summary>
    public AqlQuery WithFrom(AqlClassExpression from) =>
        new AqlQuery(Select, from, Where, OrderBy, Limit, Offset, Position);

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitQuery(this, context);

    /// <summary>
    /// Renders canonical AQL that parses back to an equivalent query. Rendering recurses through the tree, so a
    /// programmatically built tree far deeper than <see cref="AqlParser.MaxNestingDepth"/> may exhaust the stack.
    /// </summary>
    public override string ToString()
    {
        StringBuilder text = new StringBuilder().Append(Select).Append(" FROM ").Append(From);
        if (Where is not null)
        {
            text.Append(" WHERE ").Append(Where);
        }

        if (!OrderBy.IsEmpty)
        {
            text.Append(" ORDER BY ").AppendJoin(", ", OrderBy);
        }

        if (Limit is not null)
        {
            text.Append(" LIMIT ").Append(Limit.Value.ToString(CultureInfo.InvariantCulture));
            if (Offset is not null)
            {
                text.Append(" OFFSET ").Append(Offset.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        return text.ToString();
    }
}
