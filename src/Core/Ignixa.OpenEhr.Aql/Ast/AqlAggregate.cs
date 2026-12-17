// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// <c>COUNT(*)</c>, <c>COUNT([DISTINCT] path)</c>, <c>MIN(path)</c>, <c>MAX(path)</c>, <c>SUM(path)</c>, or
/// <c>AVG(path)</c>. A null <see cref="Argument"/> means <c>*</c>; <c>*</c> and <see cref="Distinct"/> are valid for
/// COUNT only.
/// </summary>
public sealed class AqlAggregate : AqlNode, IAqlColumnExpression
{
    public AqlAggregate(AqlAggregateFunction function, AqlIdentifiedPath? argument, bool distinct, AqlPosition position)
        : base(position)
    {
        AqlSyntax.ThrowIfUndefined(function, nameof(function));
        if (function != AqlAggregateFunction.Count && (argument is null || distinct))
        {
            throw new ArgumentException($"{function} takes one path and no DISTINCT.", nameof(argument));
        }

        if (argument is null && distinct)
        {
            throw new ArgumentException("COUNT(DISTINCT *) is not valid.", nameof(distinct));
        }

        Function = function;
        Argument = argument;
        Distinct = distinct;
    }

    public AqlAggregateFunction Function { get; }

    public AqlIdentifiedPath? Argument { get; }

    public bool Distinct { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitAggregate(this, context);

    public override string ToString() =>
        Function.ToString().ToUpperInvariant() + "(" + (Distinct ? "DISTINCT " : string.Empty) + (Argument?.ToString() ?? "*") + ")";
}
