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

        var roots = SelectFrom(spec, archetype, openEhrRoot, bindings, out var unresolved);
        if (unresolved is not null)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, $"the condition targetRoot names the RM attribute '{unresolved}', which the nodes it reaches do not have, so the condition does not hold", fhirPath, match.Path.Text);
            return false;
        }

        var aligned = roots.Where(root => OnLineOf(root, match) || OnLineOf(match, root)).ToList();
        if (aligned.Count == 0 && roots.Count > 0)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, name, condition.Location, "the condition targetRoot is not aligned with the mapping's openEHR path (none of its occurrences is the match, an ancestor or a descendant of it), so the match is skipped", fhirPath, match.Path.Text);
            return false;
        }

        if (roots.Count == 0 && UnresolvedAttributeBelowAbsentRoot(spec, attributes, archetype, openEhrRoot, bindings) is { } unknown)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, $"the condition targetAttribute names the RM attribute '{unknown}', which no RM type its targetRoot can reach has, so the condition does not hold", fhirPath, match.Path.Text);
            return false;
        }

        // The match's own line is bound for the attribute reads, so a path from an aligned ancestor through a repeating
        // occurrence (history/events/...) reads the match's event, not its siblings.
        var reader = new ConditionReader(this, bindings.Bind(match), attributes, name, condition.Location, fhirPath, match);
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
            if (ReferenceEquals(step.Node, ancestor.Node))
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

    /// <summary>
    /// openFHIR compatibility (core OpenEhrConditionEvaluator.java:218-240 with OpenFhirStringUtils.java:49 and 315 at
    /// 554a83b5): openFHIR evaluates <c>links</c> against the FLAT key of an ELEMENT whose value is written with pipe
    /// attributes (<c>|id</c>, <c>|code</c>, <c>|magnitude</c>, <c>|numerator</c>, <c>|ordinal</c>: IdentifierParser.java:34,
    /// QuantityParser.java:63-65 and 108-112, FhirValueReaders.java:34). Its group key keeps the pipe suffix, the attribute
    /// key <c>group/links</c> is cut at the pipe, and the cut key is the element's own, so such an element's
    /// <c>links</c> always count as present. The KDS analyte specimen mapping (<c>identifierInReference</c> under links
    /// <c>not empty</c>) relies on it: it is why the goldens hold a contained Specimen with only an identifier although the
    /// compositions have no links. Other attributes, and <c>links</c> of other nodes, are read from the RM.
    /// </summary>
    private static bool LinksCountAsPresent(RmSelection root, ArchetypePath? attribute) =>
        attribute is { Text: "links" }
        && root.Node is Element { Value: DvIdentifier or DvCodedText or DvQuantity or DvProportion or DvOrdinal };

    /// <summary>
    /// Reads the attributes of one condition below its targetRoot occurrences. A targetAttribute naming an RM attribute
    /// the nodes do not have is reported and sets <see cref="Unresolved"/>, so the condition cannot hold through it.
    /// </summary>
    private sealed class ConditionReader(
        ToFhirRun run,
        OccurrenceBindings bindings,
        IReadOnlyList<ArchetypePath?> attributes,
        string name,
        SourceLocation location,
        string? fhirPath,
        RmSelection match)
    {
        public bool Unresolved { get; private set; }

        public IReadOnlyList<AttributeRead> Read(RmSelection root) =>
            [.. attributes.Select(attribute => new AttributeRead(Select(root, attribute), LinksCountAsPresent(root, attribute)))];

        private IReadOnlyList<RmSelection> Select(RmSelection root, ArchetypePath? attribute)
        {
            var values = run._selector.Select(root, attribute, bindings, out var unresolved);
            if (unresolved is not null)
            {
                Unresolved = true;
                run.Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, location, $"the condition targetAttribute names the RM attribute '{unresolved}', which the nodes it reaches do not have, so the condition does not hold", fhirPath, match.Path.Text);
            }

            return values;
        }
    }

    /// <summary>What one targetAttribute selects below one targetRoot occurrence.</summary>
    private sealed record AttributeRead(IReadOnlyList<RmSelection> Values, bool LinksCountAsPresent);
}
