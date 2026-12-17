// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>An archetype node id (<c>at0001</c>, <c>id5.1</c>) or archetype id (<c>openEHR-EHR-OBSERVATION.blood_pressure.v1</c>).</summary>
public sealed class AqlNodeId : AqlOperand
{
    public AqlNodeId(string value, AqlPosition position)
        : base(position)
    {
        if (!AqlSyntax.IsAtCode(value) && !AqlSyntax.IsArchetypeId(value))
        {
            throw new ArgumentException($"'{value}' is neither an archetype node id nor an archetype id.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    /// <summary>True for an archetype id; false for an at/id code.</summary>
    public bool IsArchetypeId => AqlSyntax.IsArchetypeId(Value);

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitNodeId(this, context);

    public override string ToString() => Value;
}
