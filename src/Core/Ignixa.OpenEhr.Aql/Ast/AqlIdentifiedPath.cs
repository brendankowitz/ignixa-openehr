// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A FROM variable with an optional predicate and path, such as <c>o[at0001]/data/events</c>. A bare variable
/// (<c>c</c>) has neither. <see cref="Variable"/> keeps its written case; variables resolve case-insensitively.
/// </summary>
public sealed class AqlIdentifiedPath : AqlOperand, IAqlColumnExpression
{
    public AqlIdentifiedPath(string variable, AqlPredicate? predicate, AqlPath? path, AqlPosition position)
        : base(position)
    {
        AqlSyntax.ThrowIfNotVariableName(variable, nameof(variable));
        Variable = variable;
        Predicate = predicate;
        Path = path;
    }

    public string Variable { get; }

    public AqlPredicate? Predicate { get; }

    public AqlPath? Path { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitIdentifiedPath(this, context);

    public override string ToString() => Variable + Predicate + (Path is null ? string.Empty : "/" + Path);
}
