// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A standard predicate comparison <c>path op value</c>; the value is a literal or parameter.</summary>
public sealed class AqlPredicateComparison : AqlNode
{
    public AqlPredicateComparison(AqlPath path, AqlComparisonOperator comparisonOperator, AqlOperand value, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(path);
        AqlSyntax.ThrowIfUndefined(comparisonOperator, nameof(comparisonOperator));
        if (value is not (AqlLiteral or AqlParameter))
        {
            throw new ArgumentException("A predicate comparison value is a literal or parameter.", nameof(value));
        }

        Path = path;
        Operator = comparisonOperator;
        Value = value;
    }

    public AqlPath Path { get; }

    public AqlComparisonOperator Operator { get; }

    public AqlOperand Value { get; }

    public override string ToString() => $"{Path}{AqlSyntax.Symbol(Operator)}{Value}";
}
