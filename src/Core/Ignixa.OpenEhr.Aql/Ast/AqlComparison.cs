// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary><c>path op operand</c>, where the right side is a literal, parameter, or identified path.</summary>
public sealed class AqlComparison : AqlCondition
{
    public AqlComparison(AqlIdentifiedPath left, AqlComparisonOperator comparisonOperator, AqlOperand right, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(left);
        AqlSyntax.ThrowIfUndefined(comparisonOperator, nameof(comparisonOperator));
        if (right is not (AqlLiteral or AqlParameter or AqlIdentifiedPath))
        {
            throw new ArgumentException("A comparison right side is a literal, parameter, or identified path.", nameof(right));
        }

        Left = left;
        Operator = comparisonOperator;
        Right = right;
    }

    public AqlIdentifiedPath Left { get; }

    public AqlComparisonOperator Operator { get; }

    public AqlOperand Right { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitComparison(this, context);

    internal override string Render() => $"{Left} {AqlSyntax.Symbol(Operator)} {Right}";
}
