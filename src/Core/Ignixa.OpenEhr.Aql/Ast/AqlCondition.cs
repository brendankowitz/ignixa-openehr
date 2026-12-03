// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A WHERE condition. NOT binds tighter than AND, which binds tighter than OR.</summary>
public abstract class AqlCondition : AqlNode
{
    private protected AqlCondition(AqlPosition position)
        : base(position)
    {
    }
}
