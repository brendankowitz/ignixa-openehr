// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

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

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitExists(this, context);

    internal override string Render() => "EXISTS " + Path;
}
