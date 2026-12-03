// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A WHERE condition. NOT binds tighter than AND, which binds tighter than OR.</summary>
public abstract class AqlCondition : AqlNode
{
    private protected AqlCondition(AqlPosition position)
        : base(position)
    {
    }

    /// <summary>
    /// Renders the condition as AQL that parses back to the same tree. Parentheses appear only where the tree needs
    /// them, because they count towards <see cref="AqlParser.MaxNestingDepth"/>: extra groups could push legal input
    /// past the limit when reparsed.
    /// </summary>
    public sealed override string ToString() => Render();

    internal abstract string Render();

    /// <summary>
    /// How tightly the condition binds, so a parent can tell whether an operand needs a group: OR is loosest, then
    /// AND; NOT and the leaf conditions never need one.
    /// </summary>
    internal virtual int Binding => AtomBinding;

    private protected const int OrBinding = 1;

    private protected const int AndBinding = 2;

    private protected const int AtomBinding = 3;

    /// <summary>
    /// Renders an operand, grouping it unless it binds at least as tightly as <paramref name="minimumBinding"/>.
    /// A parent passes the binding that cannot be flattened into it: an AND operand must be an atom, because a nested
    /// AND would flatten into its parent and an OR would split at the lower-precedence OR.
    /// </summary>
    private protected static string RenderOperand(AqlCondition operand, int minimumBinding) =>
        operand.Binding >= minimumBinding ? operand.Render() : "(" + operand.Render() + ")";
}
