// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A real literal, held as <see cref="decimal"/> so the written digits are preserved exactly.</summary>
public sealed class AqlRealLiteral : AqlLiteral
{
    public AqlRealLiteral(decimal value, AqlPosition position)
        : base(position)
    {
        Value = value;
    }

    public decimal Value { get; }

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
