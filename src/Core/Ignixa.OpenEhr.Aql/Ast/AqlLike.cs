// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// <c>path LIKE pattern</c>. The pattern is a string or parameter; in a string, <c>?</c> matches one character,
/// <c>*</c> any run, and a backslash escapes either. Escapes are kept verbatim in the pattern text.
/// </summary>
public sealed class AqlLike : AqlCondition
{
    public AqlLike(AqlIdentifiedPath left, AqlOperand pattern, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (pattern is not (AqlStringLiteral or AqlParameter))
        {
            throw new ArgumentException("A LIKE pattern is a string or parameter.", nameof(pattern));
        }

        Left = left;
        Pattern = pattern;
    }

    public AqlIdentifiedPath Left { get; }

    public AqlOperand Pattern { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitLike(this, context);

    internal override string Render() => $"{Left} LIKE {Pattern}";
}
