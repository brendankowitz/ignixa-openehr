// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

public sealed class AqlBooleanLiteral : AqlLiteral
{
    public AqlBooleanLiteral(bool value, AqlPosition position)
        : base(position)
    {
        Value = value;
    }

    public bool Value { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitBooleanLiteral(this, context);

    public override string ToString() => Value ? "true" : "false";
}
