// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// FHIR-side conditions (<c>fhirCondition</c> of a mapping, a manual item or a model's preprocessor) in the FHIR → openEHR
/// direction, where they filter the source: each is evaluated per match, never as "does any occurrence of the source match".
/// </summary>
internal sealed partial class ToOpenEhrRun
{
    /// <summary>
    /// Whether <paramref name="condition"/> holds for <paramref name="match"/>. Its <c>targetRoot</c> is read in the
    /// frame (with <c>$fhirRoot</c> at <paramref name="fhirRoot"/>) and aligned with the match by structural location: only
    /// roots on the match's line (the match, an ancestor or a descendant) count, so a condition on one component never
    /// qualifies another. Each <c>targetAttribute</c> is read below each aligned root, and the attributes are combined with
    /// OR before the operator applies (so a negation applies to the aggregate):
    /// <list type="bullet">
    /// <item><c>one of</c> / <c>not of</c>: ordinal membership of a primitive's wire text (a string, a number as written,
    /// <c>true</c>/<c>false</c>) in the criteria, or its complement;</item>
    /// <item><c>empty</c> / <c>not empty</c>: the absence or presence of elements;</item>
    /// <item><c>type</c>: the actual R4 type of an element, with HAPI aliases (<c>DateTimeType</c>).</item>
    /// </list>
    /// No condition is true. Every expression of the condition is compiled first. Member checks use the actual focus,
    /// or its declaration where the root is absent, so an invalid <c>targetAttribute</c> or an unknown member (a misspelling,
    /// <c>fhir-schema</c>) fails closed even when the root is absent; a known optional member that is absent is absence. A <c>targetRoot</c> that selects nothing in a
    /// complete read is absent data: <c>empty</c> and <c>not of</c> hold, the others do not. Roots that are all off the
    /// match's line, a path that cannot be read, a read that skipped a <c>resolve()</c> branch (an unresolved
    /// reference is not proof of absence), and a read that reached an element admission dropped for not having its R4
    /// JSON form (something was supplied there) fail closed with an issue, whatever the operator (negations included). A root,
    /// or a value read below one, that belongs to a protected resource refuses the condition as a whole
    /// (<c>resource-withheld</c>), before it is used to align or decide presence.
    /// </summary>
    private bool Holds(MappingCondition? condition, SourceMatch match, InboundFrame frame, SourceElement fhirRoot, SourceReadOrigin origin)
    {
        if (condition is null)
        {
            return true;
        }

        var at = origin with { Location = condition.Location };
        var scope = new SourceScope(frame.Resource, fhirRoot);
        var rootQuery = Compile(condition.TargetRoot, at);
        List<SourceQuery> attributeQueries = [.. condition.TargetAttributes.Select(attribute => Compile(attribute, at)).OfType<SourceQuery>()];
        if (rootQuery is null || attributeQueries.Count != condition.TargetAttributes.Count)
        {
            return false;
        }

        if (_source.Evaluate(rootQuery, fhirRoot, scope, frame.Trail, at, out var status, out var absentTypes, out var rejectedAt) is not { } roots || status != SourceReadStatus.Complete)
        {
            ReportRejected(status, rejectedAt, rootQuery, at);
            return false;
        }

        // The roots decide the alignment and whether the condition's data is present, so a withheld one is evidence even
        // though no attribute is read from it: the condition is refused before any root is used.
        if (AnyWithheld(roots.Select(root => root.Element), at))
        {
            return false;
        }

        if (roots.Count == 0)
        {
            // An absent root supplies no actual focus for its attributes. Validate them against the root's
            // declaration rather than mistaking a statically invalid attribute for absent data.
            if (attributeQueries.Count > 0)
            {
                if (!_source.TrySpend(attributeQueries.Sum(query => (long)query.NodeCount), rootQuery.Text, at))
                {
                    return false;
                }

                var resource = FhirSource.DefinitionOf(frame.Resource.Element);
                var root = FhirSource.DefinitionOf(fhirRoot.Element);
                foreach (var query in attributeQueries)
                {
                    query.CheckAbsent(resource, root, absentTypes, step =>
                    {
                        status = SourceReadStatus.SchemaMiss;
                        _source.ReportUnknownMember(query, step, at);
                    });
                }
            }

            return status == SourceReadStatus.Complete && condition.Operator is ConditionOperator.Empty or ConditionOperator.NotOf;
        }

        var location = match.Element.Element.Location;
        List<SourceMatch> aligned = [.. roots.Where(root => OnLine(root.Element.Element.Location, location))];
        if (aligned.Count == 0)
        {
            Report(at, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.MappingSkipped, "the condition's targetRoot is not aligned with the mapping's match (it selects only siblings), so the condition does not hold", match.Element, Fidelity.Unmapped);
            return false;
        }

        List<SourceElement> values = [];
        if (condition.TargetAttributes.Count == 0)
        {
            values.AddRange(aligned.Select(root => root.Element));
        }

        foreach (var query in attributeQueries)
        {
            foreach (var root in aligned)
            {
                // A root whose type only its data tells (past a resolve()) is checked by the read itself against the
                // root's actual type: a member it does not have makes the read incomplete.
                if (_source.Evaluate(query, root.Element, scope, root.Trail, at, out var attributeStatus, out _, out var attributeRejectedAt) is not { } found
                    || attributeStatus != SourceReadStatus.Complete)
                {
                    ReportRejected(attributeStatus, attributeRejectedAt, query, at);
                    return false;
                }

                values.AddRange(found.Select(value => value.Element));
            }
        }

        if (AnyWithheld(values, at))
        {
            return false;
        }

        if (condition.Operator is ConditionOperator.OneOf or ConditionOperator.NotOf)
        {
            // Compared text is evidence the conversion consumed; presence and type tests consume nothing.
            values.ForEach(Consume);
        }

        return condition.Operator switch
        {
            ConditionOperator.OneOf => AnyCriterion(values, condition, at) is true,
            ConditionOperator.NotOf => AnyCriterion(values, condition, at) is false,
            ConditionOperator.Empty => values.Count == 0,
            ConditionOperator.NotEmpty => values.Count > 0,
            _ => values.Any(value => condition.Criteria.Any(criterion => R4Schema.MatchType([value.Element.InstanceType], criterion) is not null)),
        };
    }

    // Whether any value's wire text is one of the criteria (ordinal); a complex element has no text and is never one, and
    // is decided without a copy. Null when the work budget is spent before an answer: the read stops there and the
    // condition fails closed whatever the operator.
    private bool? AnyCriterion(List<SourceElement> values, MappingCondition condition, SourceReadOrigin origin)
    {
        foreach (var value in values)
        {
            if (_source.PrimitiveText(value, origin) is { } text && condition.Criteria.Contains(text, StringComparer.Ordinal))
            {
                return true;
            }

            if (_source.WorkSpent)
            {
                return null;
            }
        }

        return false;
    }

    // A read that reached an element admission dropped is not used: say where, at the condition or selector.
    private void ReportRejected(SourceReadStatus status, string? rejectedAt, SourceQuery query, SourceReadOrigin origin)
    {
        if (status == SourceReadStatus.RejectedData)
        {
            _source.ReportRejectedReach(rejectedAt, query.Text, origin);
        }
    }

    // Whether two view locations are on one line: the same element, or one an ancestor of the other.
    private static bool OnLine(string left, string right) =>
        left == right || IsAncestor(left, right) || IsAncestor(right, left);

    private static bool IsAncestor(string ancestor, string descendant) =>
        descendant.Length > ancestor.Length && descendant.StartsWith(ancestor, StringComparison.Ordinal) && descendant[ancestor.Length] is '.' or '[';
}
