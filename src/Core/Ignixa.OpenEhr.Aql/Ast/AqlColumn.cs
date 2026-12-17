// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A SELECT column with an optional <c>AS</c> alias. <see cref="AliasPosition"/> is where the alias name was written,
/// or <see cref="AqlPosition.None"/> when there is no alias or the column was built rather than parsed.
/// </summary>
public sealed class AqlColumn : AqlNode
{
    public AqlColumn(IAqlColumnExpression expression, string? alias, AqlPosition position)
        : this(expression, alias, position, AqlPosition.None)
    {
    }

    public AqlColumn(IAqlColumnExpression expression, string? alias, AqlPosition position, AqlPosition aliasPosition)
        : base(position)
    {
        if (expression is not (AqlIdentifiedPath or AqlAggregate or AqlFunctionCall or AqlLiteral))
        {
            throw new ArgumentException("A column is an identified path, aggregate, function call, or literal.", nameof(expression));
        }

        if (alias is not null)
        {
            AqlSyntax.ThrowIfNotVariableName(alias, nameof(alias));
        }
        else if (aliasPosition != AqlPosition.None)
        {
            throw new ArgumentException("A column without an alias has no alias position.", nameof(aliasPosition));
        }

        Expression = expression;
        Alias = alias;
        AliasPosition = aliasPosition;
    }

    public IAqlColumnExpression Expression { get; }

    public string? Alias { get; }

    public AqlPosition AliasPosition { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitColumn(this, context);

    public override string ToString() => Expression + (Alias is null ? string.Empty : " AS " + Alias);
}
