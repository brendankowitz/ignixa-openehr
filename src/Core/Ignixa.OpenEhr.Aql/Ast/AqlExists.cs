// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

public sealed class AqlExists : AqlCondition
{
    public AqlExists(AqlIdentifiedPath path, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(path);
        Path = path;
    }

    public AqlIdentifiedPath Path { get; }

    internal override string Render() => "EXISTS " + Path;
}
