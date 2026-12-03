// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    internal override string Render() => "NOT " + RenderOperand(Operand, AtomBinding);
}
