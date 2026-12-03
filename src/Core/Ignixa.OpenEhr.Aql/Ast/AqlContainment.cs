// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A FROM containment expression: a class expression, or an AND/OR of containments.</summary>
public abstract class AqlContainment : AqlNode
{
    private protected AqlContainment(AqlPosition position)
        : base(position)
    {
    }

    /// <summary>Renders the containment as AQL that parses back to the same tree.</summary>
    public abstract override string ToString();

    /// <summary>
    /// Renders an AND/OR operand. A class with its own CONTAINS is parenthesised: CONTAINS takes the whole AND/OR
    /// expression to its right, so unparenthesised its following siblings would reparse as its children.
    /// </summary>
    private protected static string RenderOperand(AqlContainment operand) =>
        operand is AqlClassExpression { Contains: not null } ? "(" + operand + ")" : operand.ToString();
}
