// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A string, integer, real, or boolean literal.</summary>
public abstract class AqlLiteral : AqlOperand
{
    private protected AqlLiteral(AqlPosition position)
        : base(position)
    {
    }
}
