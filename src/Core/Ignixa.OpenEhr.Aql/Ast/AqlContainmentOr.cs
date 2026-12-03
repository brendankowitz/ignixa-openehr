// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>Containments of which at least one must hold. N-ary, like <see cref="AqlContainmentAnd"/>.</summary>
public sealed class AqlContainmentOr : AqlContainment
{
    public AqlContainmentOr(ImmutableArray<AqlContainment> operands, AqlPosition position)
        : base(position)
    {
        AqlSyntax.ThrowIfFewerThanTwo(operands, nameof(operands));
        Operands = operands;
    }

    public ImmutableArray<AqlContainment> Operands { get; }

    public override string ToString() => "(" + string.Join(" OR ", Operands.Select(RenderOperand)) + ")";
}
