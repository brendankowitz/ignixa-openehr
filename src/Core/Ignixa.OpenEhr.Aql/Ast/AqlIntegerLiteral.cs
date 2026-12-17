// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

public sealed class AqlIntegerLiteral : AqlLiteral
{
    public AqlIntegerLiteral(long value, AqlPosition position)
        : base(position)
    {
        Value = value;
    }

    public long Value { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitIntegerLiteral(this, context);

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
