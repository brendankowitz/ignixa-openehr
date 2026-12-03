// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// Conditions that must all hold. N-ary: an unparenthesised chain is one node, so a long chain stays shallow.
/// Parenthesised groups are kept as nested nodes.
/// </summary>
public sealed class AqlAnd : AqlCondition
{
    public AqlAnd(ImmutableArray<AqlCondition> operands, AqlPosition position)
        : base(position)
    {
        AqlSyntax.ThrowIfFewerThanTwo(operands, nameof(operands));
        Operands = operands;
    }

    public ImmutableArray<AqlCondition> Operands { get; }

    public override string ToString() => "(" + string.Join(" AND ", Operands) + ")";
}
