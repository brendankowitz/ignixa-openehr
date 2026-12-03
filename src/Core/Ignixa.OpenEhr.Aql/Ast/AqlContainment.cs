// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A FROM containment expression: a class expression, or an AND/OR of containments.</summary>
public abstract class AqlContainment : AqlNode
{
    private protected AqlContainment(AqlPosition position)
        : base(position)
    {
    }
}
