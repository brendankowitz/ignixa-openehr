// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A node predicate <c>[...]</c>: an optional archetype node id (or archetype id, or parameter), an optional name
/// value that requires the node id (<c>[at0002, 'Systolic']</c>), and AND-joined standard comparisons
/// (<c>[at0002 and name/value='Systolic']</c>, <c>[name/value=$n]</c>). At least one node id or comparison is present.
/// </summary>
public sealed class AqlPredicate : AqlNode
{
    public AqlPredicate(
        AqlOperand? archetypeNodeId,
        AqlOperand? nameValue,
        ImmutableArray<AqlPredicateComparison> comparisons,
        AqlPosition position)
        : base(position)
    {
        if (archetypeNodeId is not (null or AqlNodeId or AqlParameter))
        {
            throw new ArgumentException("A predicate node id is a node id, archetype id, or parameter.", nameof(archetypeNodeId));
        }

        if (nameValue is not (null or AqlStringLiteral or AqlParameter))
        {
            throw new ArgumentException("A predicate name value is a string or parameter.", nameof(nameValue));
        }

        if (nameValue is not null && archetypeNodeId is null)
        {
            throw new ArgumentException("A predicate name value requires a node id.", nameof(nameValue));
        }

        if (comparisons.IsDefault)
        {
            throw new ArgumentException("Comparisons must be initialized.", nameof(comparisons));
        }

        if (archetypeNodeId is null && comparisons.IsEmpty)
        {
            throw new ArgumentException("A predicate has a node id or at least one comparison.", nameof(comparisons));
        }

        if (comparisons.Any(comparison => comparison is null))
        {
            throw new ArgumentException("A predicate comparison must not be null.", nameof(comparisons));
        }

        // The shorthand and the standard archetype_node_id equality are one constraint, so a predicate holds only one;
        // the rendering writes the node id first and would not reparse otherwise.
        if ((archetypeNodeId is null ? 0 : 1) + comparisons.Count(comparison => comparison.ConstrainsArchetypeNodeId) > 1)
        {
            throw new ArgumentException("A predicate constrains the archetype node id at most once.", nameof(comparisons));
        }

        ArchetypeNodeId = archetypeNodeId;
        NameValue = nameValue;
        Comparisons = comparisons;
    }

    public AqlOperand? ArchetypeNodeId { get; }

    public AqlOperand? NameValue { get; }

    public ImmutableArray<AqlPredicateComparison> Comparisons { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitPredicate(this, context);

    public override string ToString()
    {
        StringBuilder text = new StringBuilder("[");
        if (ArchetypeNodeId is not null)
        {
            text.Append(ArchetypeNodeId);
            if (NameValue is not null)
            {
                text.Append(", ").Append(NameValue);
            }
        }

        foreach (AqlPredicateComparison comparison in Comparisons)
        {
            text.Append(text.Length == 1 ? string.Empty : " and ").Append(comparison);
        }

        return text.Append(']').ToString();
    }
}
