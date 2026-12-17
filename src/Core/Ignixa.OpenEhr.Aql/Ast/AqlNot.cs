// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

public sealed class AqlNot : AqlCondition
{
    public AqlNot(AqlCondition operand, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(operand);
        Operand = operand;
    }

    public AqlCondition Operand { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitNot(this, context);

    internal override string Render() => "NOT " + RenderOperand(Operand, AtomBinding);
}
