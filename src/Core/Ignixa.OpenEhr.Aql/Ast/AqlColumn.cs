// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A SELECT column with an optional <c>AS</c> alias.</summary>
public sealed class AqlColumn : AqlNode
{
    public AqlColumn(IAqlColumnExpression expression, string? alias, AqlPosition position)
        : base(position)
    {
        if (expression is not (AqlIdentifiedPath or AqlAggregate))
        {
            throw new ArgumentException("A column is an identified path or aggregate.", nameof(expression));
        }

        if (alias is not null)
        {
            AqlSyntax.ThrowIfNotVariableName(alias, nameof(alias));
        }

        Expression = expression;
        Alias = alias;
    }

    public IAqlColumnExpression Expression { get; }

    public string? Alias { get; }

    public override string ToString() => Expression + (Alias is null ? string.Empty : " AS " + Alias);
}
