// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A real literal, held as <see cref="decimal"/>. The parser rejects literals a decimal cannot hold without rounding,
/// so <see cref="Value"/> equals the written number exactly.
/// </summary>
public sealed class AqlRealLiteral : AqlLiteral
{
    public AqlRealLiteral(decimal value, AqlPosition position)
        : base(position)
    {
        Value = value;
    }

    public decimal Value { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitRealLiteral(this, context);

    /// <summary>
    /// Renders the value with a decimal point, appending <c>.0</c> to an integral value of scale zero, so the text
    /// reparses as a real rather than an integer (which may also be out of integer range).
    /// </summary>
    public override string ToString()
    {
        string text = Value.ToString(CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) ? text : text + ".0";
    }
}
