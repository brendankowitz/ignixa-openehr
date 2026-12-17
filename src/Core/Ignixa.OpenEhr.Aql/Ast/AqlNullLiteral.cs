// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>The <c>NULL</c> literal.</summary>
public sealed class AqlNullLiteral : AqlLiteral
{
    public AqlNullLiteral(AqlPosition position)
        : base(position)
    {
    }

    public override string ToString() => "NULL";
}
