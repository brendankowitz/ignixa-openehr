// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// <c>path MATCHES {..., TERMINOLOGY(...), ...}</c>: a MATCHES list holding at least one <c>TERMINOLOGY()</c> call
/// beside optional literals and parameters. The bare form <c>path MATCHES TERMINOLOGY(...)</c> is the same
/// condition with one value; both render braced. A list without a call is an <see cref="AqlMatches"/>.
/// </summary>
public sealed class AqlMatchesTerminology : AqlCondition
{
    public AqlMatchesTerminology(AqlIdentifiedPath left, ImmutableArray<AqlOperand> values, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (values.IsDefaultOrEmpty)
        {
            throw new ArgumentException("MATCHES has at least one value.", nameof(values));
        }

        if (values.Any(value => value is not (AqlLiteral or AqlParameter or AqlFunctionCall { Function: AqlFunction.Terminology })))
        {
            throw new ArgumentException("MATCHES values are literals, parameters, or TERMINOLOGY() calls.", nameof(values));
        }

        if (!values.Any(value => value is AqlFunctionCall))
        {
            throw new ArgumentException("A terminology MATCHES holds at least one TERMINOLOGY() call; use AqlMatches otherwise.", nameof(values));
        }

        Left = left;
        Values = values;
    }

    public AqlIdentifiedPath Left { get; }

    public ImmutableArray<AqlOperand> Values { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitMatchesTerminology(this, context);

    internal override string Render() => $"{Left} MATCHES {{{string.Join(", ", Values)}}}";
}
