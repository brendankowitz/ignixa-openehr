// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

public sealed class AqlOrderBy : AqlNode
{
    public AqlOrderBy(AqlIdentifiedPath path, AqlSortDirection direction, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(path);
        AqlSyntax.ThrowIfUndefined(direction, nameof(direction));
        Path = path;
        Direction = direction;
    }

    public AqlIdentifiedPath Path { get; }

    public AqlSortDirection Direction { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitOrderBy(this, context);

    public override string ToString() => Path + (Direction == AqlSortDirection.Descending ? " DESC" : " ASC");
}
