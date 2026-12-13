// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// <c>openehrCondition</c> evaluation. In the openEHR to FHIR direction conditions are input-side: an openEHR condition
/// filters the openEHR matches; a <c>fhirCondition</c> neither creates nor filters FHIR content (see
/// <see cref="TypeGuardExcludes"/> for openFHIR's one exception).
/// </summary>
internal sealed partial class ToFhirRun
{
    /// <summary>
    /// Returns whether <paramref name="condition"/> holds for <paramref name="match"/>. Its <c>targetRoot</c> is correlated
    /// with the match by source occurrence: only occurrences on the match's own line (an ancestor, the match itself or a
    /// descendant) are considered, so a condition on one event never qualifies another. When the targetRoot finds
    /// occurrences but none is on that line (a sibling field) the paths are not aligned: reported, and the condition does
    /// not hold. When it finds none the data is absent (<c>empty</c> and <c>not of</c> hold). Each <c>targetAttribute</c>
    /// is read below the occurrences (an ELEMENT's value attributes included, so <c>items[at0005]/defining_code/code_string</c>
    /// works); several combine with OR. A path naming an RM attribute the nodes do not have is reported and the condition
    /// does not hold, whatever the operator.
    /// </summary>
    private bool Holds(MappingCondition? condition, RmSelection match, RmSelection archetype, RmSelection openEhrRoot, OccurrenceBindings bindings, string name, string? fhirPath)
    {
        if (condition is null)
        {
            return true;
        }

        if (OpenEhrPathSpec.Parse(condition.TargetRoot, out var error) is not { } spec)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, $"the condition targetRoot does not parse ({error}), so the condition does not hold", fhirPath, match.Path.Text);
            return false;
        }

        List<ArchetypePath?> attributes = [];
        foreach (var attribute in condition.TargetAttributes)
        {
            var parsed = ArchetypePath.Parse(attribute);
            if (!parsed.IsSuccess || parsed.Path.IsAbsolute)
            {
                Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, "a condition targetAttribute is not a relative archetype path, so the condition does not hold", fhirPath, match.Path.Text);
                return false;
            }

            attributes.Add(parsed.Path);
        }

        if (attributes.Count == 0)
        {
            attributes.Add(null);
        }

        var frame = bindings.Bind(match);
        var roots = SelectFrom(spec, archetype, openEhrRoot, frame, out var unresolved);
        if (unresolved is not null)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, $"the condition targetRoot {OpenEhrSelector.Describe(unresolved)}, so the condition does not hold", fhirPath, match.Path.Text);
            return false;
        }

        var aligned = roots.Where(root => OnLineOf(root, match) || OnLineOf(match, root)).ToList();
        if (aligned.Count == 0 && roots.Count > 0)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, name, condition.Location, "the condition targetRoot is not aligned with the mapping's openEHR path (none of its occurrences is the match, an ancestor or a descendant of it), so the match is skipped", fhirPath, match.Path.Text);
            return false;
        }

        if (roots.Count == 0 && UnresolvedAttributeBelowAbsentRoot(spec, attributes, archetype, openEhrRoot, frame) is { } unknown)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, $"the condition targetAttribute, read below its targetRoot, {OpenEhrSelector.Describe(unknown)}, so the condition does not hold", fhirPath, match.Path.Text);
            return false;
        }

        var reader = new ConditionReader(_selector, frame, attributes, unresolved =>
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, $"the condition targetAttribute {OpenEhrSelector.Describe(unresolved)}, so the condition does not hold", fhirPath, match.Path.Text));
        var read = aligned.Select(reader.Read).ToList();
        if (reader.Unresolved)
        {
            return false;
        }

        var values = read.SelectMany(root => root.SelectMany(attribute => attribute.Values)).ToList();
        var present = read.Any(root => root.Any(attribute => attribute.LinksCountAsPresent || attribute.Values.Any(value => !IsEmpty(value.Node))));
        return condition.Operator switch
        {
            ConditionOperator.OneOf => values.Any(value => TextOf(value.Node) is { } text && condition.Criteria.Contains(text)),
            ConditionOperator.NotOf => !values.Any(value => TextOf(value.Node) is { } text && condition.Criteria.Contains(text)),
            ConditionOperator.Empty => !present,
            ConditionOperator.NotEmpty => present,
            _ => values.Any(value => TypeMatches(value.Node, condition.Criteria)),
        };
    }

    private static bool IsEmpty(object node) => node is "" or Element { Value: null, NullFlavour: null };

    /// <summary>
    /// When the targetRoot finds no data, checks each targetAttribute against the RM statically, as the continuation of
    /// the targetRoot path (the selector checks the steps past where the data ends): the first attribute name no RM type
    /// reachable there has, so a misspelt attribute is an error rather than absent data.
    /// </summary>
    private string? UnresolvedAttributeBelowAbsentRoot(OpenEhrPathSpec spec, IReadOnlyList<ArchetypePath?> attributes, RmSelection archetype, RmSelection openEhrRoot, OccurrenceBindings bindings)
    {
        foreach (var attribute in attributes.OfType<ArchetypePath>())
        {
            var text = spec.Relative is { } relative ? relative.Text + "/" + attribute.Text : attribute.Text;
            if (ArchetypePath.Parse(text) is { IsSuccess: true, Path: { } combined })
            {
                SelectFrom(spec with { Relative = combined }, archetype, openEhrRoot, bindings, out var unresolved);
                if (unresolved is not null)
                {
                    return unresolved;
                }
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="ancestor"/> is <paramref name="selection"/> or one of the occurrences it was reached through.</summary>
    private static bool OnLineOf(RmSelection ancestor, RmSelection selection)
    {
        for (var step = selection; step is not null; step = step.Parent)
        {
            if (step.Path.Text == ancestor.Path.Text)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a node (an ELEMENT's value) conforms to one of the RM type names (<c>DV_INTERVAL</c> matches every DV_INTERVAL).</summary>
    private static bool TypeMatches(object node, IReadOnlyList<string> criteria)
    {
        var value = node is Element element ? element.Value : node;
        return value is not null && RmTypeRegistry.TryGetByClrType(value.GetType(), out var info) && criteria.Any(info.Conforms);
    }

    /// <summary>The text a node compares with <c>one of</c>/<c>not of</c> criteria: a string, a number, or a code (coded text, CODE_PHRASE) or text.</summary>
    private static string? TextOf(object node) => node switch
    {
        string text => text,
        bool flag => flag ? "true" : "false",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        Element element => element.Value is { } value ? TextOf(value) : null,
        DvCodedText coded => coded.DefiningCode?.CodeString,
        DvText text => text.Value,
        CodePhrase phrase => phrase.CodeString,
        _ => null,
    };

}
