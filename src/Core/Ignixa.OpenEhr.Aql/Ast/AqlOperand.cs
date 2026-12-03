// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A value position: identified path, parameter, literal, or node id.</summary>
public abstract class AqlOperand : AqlNode
{
    private protected AqlOperand(AqlPosition position)
        : base(position)
    {
    }
}
