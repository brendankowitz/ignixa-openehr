// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// Containments that must all hold. N-ary: a chain <c>a AND b AND c</c> is one node with three operands, so long
/// chains do not deepen the tree.
/// </summary>
public sealed class AqlContainmentAnd : AqlContainment
{
    public AqlContainmentAnd(ImmutableArray<AqlContainment> operands, AqlPosition position)
        : base(position)
    {
        AqlSyntax.ThrowIfFewerThanTwo(operands, nameof(operands));
        Operands = operands;
    }

    public ImmutableArray<AqlContainment> Operands { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitContainmentAnd(this, context);

    internal override string Render(bool followed) => RenderOperands(Operands, isAnd: true, followed);
}
