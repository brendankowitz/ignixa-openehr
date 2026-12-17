// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// An RM class in FROM, such as <c>COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] CONTAINS ...</c>.
/// <see cref="RmType"/> is upper-case invariant. At most one predicate form applies: only <c>EHR</c> carries an
/// <see cref="EhrId"/>; only classes other than EHR and VERSION carry an <see cref="ArchetypeId"/>; only non-EHR
/// classes carry a <see cref="StandardPredicate"/> such as <c>[uid/value=$uid]</c>; only <c>VERSION</c> carries a
/// <see cref="VersionSelector"/>.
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
        : this(rmType, variable, archetypeId, ehrId, null, null, contains, position)
    {
    }

    public AqlClassExpression(
        string rmType,
        string? variable,
        AqlOperand? archetypeId,
        AqlEhrIdPredicate? ehrId,
        AqlPredicate? standardPredicate,
        AqlVersionSelector? versionSelector,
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

        // A VERSION is identified by uid or selected by LATEST_VERSION/ALL_VERSIONS, never by archetype; the parser
        // rejects [openEHR-...] on VERSION, so a programmatic one would render a query that does not parse.
        if (archetypeId is not null && RmType == "VERSION")
        {
            throw new ArgumentException("VERSION does not take an archetype predicate.", nameof(archetypeId));
        }

        if (ehrId is not null && !isEhr)
        {
            throw new ArgumentException("Only EHR takes an ehr_id predicate.", nameof(ehrId));
        }

        if (versionSelector is { } selector)
        {
            AqlSyntax.ThrowIfUndefined(selector, nameof(versionSelector));
            if (RmType != "VERSION")
            {
                throw new ArgumentException("Only VERSION takes LATEST_VERSION or ALL_VERSIONS.", nameof(versionSelector));
            }
        }

        if (standardPredicate is not null
            && (isEhr || archetypeId is not null || versionSelector is not null || !IsStandardPredicate(standardPredicate)))
        {
            throw new ArgumentException(
                "A class standard predicate holds only comparisons, none on archetype_node_id, on a non-EHR class with no archetype id or version selector.",
                nameof(standardPredicate));
        }

        Variable = variable;
        ArchetypeId = archetypeId;
        EhrId = ehrId;
        StandardPredicate = standardPredicate;
        VersionSelector = versionSelector;
        Contains = contains;
    }

    public string RmType { get; }

    public string? Variable { get; }

    /// <summary>The archetype id (<see cref="AqlNodeId"/>) or <see cref="AqlParameter"/> constraining the class.</summary>
    public AqlOperand? ArchetypeId { get; }

    public AqlEhrIdPredicate? EhrId { get; }

    /// <summary>
    /// A comparisons-only predicate on the class's own attributes, such as <c>[uid/value=$uid]</c> on a COMPOSITION or
    /// <c>[commit_audit/time_committed/value &gt; $t]</c> on a VERSION. Never constrains the archetype node id, which is
    /// <see cref="ArchetypeId"/>.
    /// </summary>
    public AqlPredicate? StandardPredicate { get; }

    /// <summary><c>[LATEST_VERSION]</c> or <c>[ALL_VERSIONS]</c> on a VERSION class.</summary>
    public AqlVersionSelector? VersionSelector { get; }

    public AqlContainment? Contains { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitClassExpression(this, context);

    /// <summary>
    /// Returns a copy with <paramref name="ehrId"/> set; used to bind an implicit EHR id. Replaces any existing
    /// predicate, including an explicit one from the query text: a caller binding an implicit id must first check
    /// <see cref="EhrId"/> and either refuse or enforce both.
    /// </summary>
    public AqlClassExpression WithEhrId(AqlEhrIdPredicate? ehrId) =>
        new AqlClassExpression(RmType, Variable, ArchetypeId, ehrId, StandardPredicate, VersionSelector, Contains, Position);

    /// <summary>
    /// True for a predicate that is only comparisons, none of whose paths names <c>archetype_node_id</c> in any case or
    /// position: it renders and reparses as a standard predicate. Any mention of the node id stays with the
    /// archetype id rules, which reject the forms they do not support rather than reading them as a class predicate.
    /// </summary>
    internal static bool IsStandardPredicate(AqlPredicate predicate) =>
        predicate is { ArchetypeNodeId: null, Comparisons.IsEmpty: false }
        && !predicate.Comparisons.Any(comparison => comparison.Path.Segments.Any(
            segment => string.Equals(segment.Attribute, "archetype_node_id", StringComparison.OrdinalIgnoreCase)));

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
        else if (StandardPredicate is not null)
        {
            head += StandardPredicate;
        }
        else if (VersionSelector is not null)
        {
            head += VersionSelector == AqlVersionSelector.LatestVersion ? "[LATEST_VERSION]" : "[ALL_VERSIONS]";
        }

        if (Contains is null)
        {
            return head;
        }

        string text = head + " CONTAINS " + Contains.Render(followed: false);
        return followed ? "(" + text + ")" : text;
    }
}
