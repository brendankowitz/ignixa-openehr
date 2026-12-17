// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>Conditions of which at least one must hold. N-ary, like <see cref="AqlAnd"/>.</summary>
public sealed class AqlOr : AqlCondition
{
    public AqlOr(ImmutableArray<AqlCondition> operands, AqlPosition position)
        : base(position)
    {
        AqlSyntax.ThrowIfFewerThanTwo(operands, nameof(operands));
        Operands = operands;
    }

    public ImmutableArray<AqlCondition> Operands { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitOr(this, context);

    internal override int Binding => OrBinding;

    internal override string Render() => string.Join(" OR ", Operands.Select(operand => RenderOperand(operand, AndBinding)));
}
