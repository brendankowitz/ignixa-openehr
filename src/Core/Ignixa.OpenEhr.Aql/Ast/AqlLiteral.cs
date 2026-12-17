// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A string, integer, real, boolean, or NULL literal; it may also be a SELECT column.</summary>
public abstract class AqlLiteral : AqlOperand, IAqlColumnExpression
{
    private protected AqlLiteral(AqlPosition position)
        : base(position)
    {
    }
}
