// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A FROM containment expression: a class expression, or an AND/OR of containments.</summary>
public abstract class AqlContainment : AqlNode
{
    private protected AqlContainment(AqlPosition position)
        : base(position)
    {
    }

    /// <summary>
    /// Renders the containment as AQL that parses back to the same tree. Parentheses appear only where the tree needs
    /// them, because they count towards <see cref="AqlParser.MaxNestingDepth"/>: extra groups could push legal input
    /// past the limit when reparsed.
    /// </summary>
    public sealed override string ToString() => Render(followed: false);

    /// <param name="followed">
    /// Whether more operands of an enclosing AND/OR follow this text before its group closes. CONTAINS takes the
    /// whole AND/OR expression to its right, so a class with its own CONTAINS must then be grouped.
    /// </param>
    internal abstract string Render(bool followed);

    /// <summary>
    /// Joins AND/OR operands, grouping one only where reparsing would otherwise change the tree: a nested chain of
    /// the same kind would flatten into its parent, and an OR under AND would split at the lower-precedence OR.
    /// </summary>
    private protected static string RenderOperands(ImmutableArray<AqlContainment> operands, bool isAnd, bool followed)
    {
        IEnumerable<string> rendered = operands.Select((operand, index) =>
        {
            bool grouped = operand switch
            {
                AqlClassExpression => false,
                AqlContainmentAnd => isAnd,
                _ => true,
            };
            return grouped
                ? "(" + operand.Render(followed: false) + ")"
                : operand.Render(followed || index < operands.Length - 1);
        });
        return string.Join(isAnd ? " AND " : " OR ", rendered);
    }
}
