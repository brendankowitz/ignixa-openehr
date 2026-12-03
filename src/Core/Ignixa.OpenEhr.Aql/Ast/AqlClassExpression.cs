// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// An RM class in FROM, such as <c>COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] CONTAINS ...</c>.
/// <see cref="RmType"/> is upper-case invariant. Only <c>EHR</c> carries an <see cref="EhrId"/>; only non-EHR
/// classes carry an <see cref="ArchetypeId"/>.
/// </summary>
public sealed class AqlClassExpression : AqlContainment
{
    public AqlClassExpression(
        string rmType,
        string? variable,
        AqlOperand? archetypeId,
        AqlEhrIdPredicate? ehrId,
        AqlContainment? contains,
        AqlPosition position)
        : base(position)
    {
        if (!AqlSyntax.IsIdentifier(rmType))
        {
            throw new ArgumentException($"'{rmType}' is not a valid RM type name.", nameof(rmType));
        }

        if (variable is not null)
        {
            AqlSyntax.ThrowIfNotVariableName(variable, nameof(variable));
        }

        RmType = rmType.ToUpperInvariant();
        bool isEhr = RmType == "EHR";
        if (archetypeId is not (null or AqlParameter) && archetypeId is not AqlNodeId { IsArchetypeId: true })
        {
            throw new ArgumentException("A class archetype predicate is an archetype id or parameter.", nameof(archetypeId));
        }

        if (archetypeId is not null && isEhr)
        {
            throw new ArgumentException("EHR does not take an archetype predicate.", nameof(archetypeId));
        }

        if (ehrId is not null && !isEhr)
        {
            throw new ArgumentException("Only EHR takes an ehr_id predicate.", nameof(ehrId));
        }

        Variable = variable;
        ArchetypeId = archetypeId;
        EhrId = ehrId;
        Contains = contains;
    }

    public string RmType { get; }

    public string? Variable { get; }

    /// <summary>The archetype id (<see cref="AqlNodeId"/>) or <see cref="AqlParameter"/> constraining the class.</summary>
    public AqlOperand? ArchetypeId { get; }

    public AqlEhrIdPredicate? EhrId { get; }

    public AqlContainment? Contains { get; }

    /// <summary>
    /// Returns a copy with <paramref name="ehrId"/> set; used to bind an implicit EHR id. Replaces any existing
    /// predicate, including an explicit one from the query text: a caller binding an implicit id must first check
    /// <see cref="EhrId"/> and either refuse or enforce both.
    /// </summary>
    public AqlClassExpression WithEhrId(AqlEhrIdPredicate? ehrId) =>
        new AqlClassExpression(RmType, Variable, ArchetypeId, ehrId, Contains, Position);

    internal override string Render(bool followed)
    {
        string head = RmType + (Variable is null ? string.Empty : " " + Variable);
        if (ArchetypeId is not null)
        {
            head += "[" + ArchetypeId + "]";
        }
        else if (EhrId is not null)
        {
            head += EhrId;
        }

        if (Contains is null)
        {
            return head;
        }

        string text = head + " CONTAINS " + Contains.Render(followed: false);
        return followed ? "(" + text + ")" : text;
    }
}
