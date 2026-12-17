// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>One RM attribute step with an optional node predicate, such as <c>items[at0004]</c>.</summary>
public sealed class AqlPathSegment : AqlNode
{
    public AqlPathSegment(string attribute, AqlPredicate? predicate, AqlPosition position)
        : base(position)
    {
        if (!AqlSyntax.IsIdentifier(attribute))
        {
            throw new ArgumentException($"'{attribute}' is not a valid attribute name.", nameof(attribute));
        }

        Attribute = attribute;
        Predicate = predicate;
    }

    public string Attribute { get; }

    public AqlPredicate? Predicate { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitPathSegment(this, context);

    public override string ToString() => Attribute + Predicate;
}
