// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A comparison with a function call on at least one side, such as <c>LENGTH(c/name/value) &gt; 3</c> or
/// <c>c/time &lt; NOW()</c>. The left side is an identified path or call; the right is a literal, parameter, identified
/// path, or call. A comparison without a call is an <see cref="AqlComparison"/>.
/// </summary>
public sealed class AqlFunctionComparison : AqlCondition
{
    public AqlFunctionComparison(AqlOperand left, AqlComparisonOperator comparisonOperator, AqlOperand right, AqlPosition position)
        : base(position)
    {
        if (left is not (AqlIdentifiedPath or AqlFunctionCall))
        {
            throw new ArgumentException("A function comparison left side is an identified path or function call.", nameof(left));
        }

        AqlSyntax.ThrowIfUndefined(comparisonOperator, nameof(comparisonOperator));
        if (right is not (AqlLiteral or AqlParameter or AqlIdentifiedPath or AqlFunctionCall))
        {
            throw new ArgumentException("A function comparison right side is a literal, parameter, identified path, or function call.", nameof(right));
        }

        if (left is not AqlFunctionCall && right is not AqlFunctionCall)
        {
            throw new ArgumentException("A function comparison has a function call on at least one side; use AqlComparison otherwise.", nameof(left));
        }

        Left = left;
        Operator = comparisonOperator;
        Right = right;
    }

    public AqlOperand Left { get; }

    public AqlComparisonOperator Operator { get; }

    public AqlOperand Right { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitFunctionComparison(this, context);

    internal override string Render() => $"{Left} {AqlSyntax.Symbol(Operator)} {Right}";
}
