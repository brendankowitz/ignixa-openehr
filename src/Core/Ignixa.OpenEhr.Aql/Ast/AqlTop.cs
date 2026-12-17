// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// <c>TOP n [FORWARD | BACKWARD]</c> in SELECT: at most <see cref="Count"/> rows. AQL 1.1 deprecates TOP in favour
/// of LIMIT, and a query holds one or the other, never both. <see cref="Direction"/> is null when not written.
/// </summary>
public sealed class AqlTop : AqlNode
{
    public AqlTop(int count, AqlTopDirection? direction, AqlPosition position)
        : base(position)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        if (direction is { } value)
        {
            AqlSyntax.ThrowIfUndefined(value, nameof(direction));
        }

        Count = count;
        Direction = direction;
    }

    public int Count { get; }

    public AqlTopDirection? Direction { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitTop(this, context);

    public override string ToString() => Direction switch
    {
        AqlTopDirection.Forward => $"TOP {Count} FORWARD",
        AqlTopDirection.Backward => $"TOP {Count} BACKWARD",
        _ => $"TOP {Count}",
    };
}
