// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A string literal with escapes resolved. AQL writes dates and times as strings; <see cref="Temporal"/>
/// reports whether the value has an ISO 8601 extended date, time, or date-time shape.
/// </summary>
public sealed class AqlStringLiteral : AqlLiteral
{
    public AqlStringLiteral(string value, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
        Temporal = AqlSyntax.ClassifyTemporal(value);
    }

    public string Value { get; }

    public AqlTemporalKind Temporal { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitStringLiteral(this, context);

    public override string ToString() => AqlSyntax.Quote(Value);
}
