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
    /// Returns whether <paramref name="condition"/> holds for <paramref name="match"/>. The <c>targetRoot</c> occurrences
    /// considered are those on the match's own line (an ancestor, the match itself or a descendant), or every occurrence
    /// when none is; each <c>targetAttribute</c> is read below them (an ELEMENT's value attributes included, so
    /// <c>items[at0005]/defining_code/code_string</c> works). Several attributes combine with OR.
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
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, condition.Location, $"the condition targetRoot names the RM attribute '{unresolved}', which the nodes it reaches do not have", fhirPath, match.Path.Text);
        }

        var related = roots.Where(root => OnLineOf(root, match) || OnLineOf(match, root)).ToList();
        var considered = related.Count > 0 ? related : roots;
        var context = new ConditionContext(this, bindings, attributes, name, condition.Location, fhirPath, match);
        return condition.Operator switch
        {
            ConditionOperator.OneOf => considered.Any(root => context.Texts(root).Any(condition.Criteria.Contains)),
            ConditionOperator.NotOf => !considered.Any(root => context.Texts(root).Any(condition.Criteria.Contains)),
            ConditionOperator.Empty => !considered.Any(context.IsPresent),
            ConditionOperator.NotEmpty => considered.Any(context.IsPresent),
            _ => considered.Any(root => context.Values(root).Any(value => TypeMatches(value.Node, condition.Criteria))),
        };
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

    /// <summary>The attributes of one condition evaluation and how to read them below a targetRoot occurrence.</summary>
    private sealed class ConditionContext(
        ToFhirRun run,
        OccurrenceBindings bindings,
        IReadOnlyList<ArchetypePath?> attributes,
        string name,
        SourceLocation location,
        string? fhirPath,
        RmSelection match)
    {
        public IEnumerable<RmSelection> Values(RmSelection root) => attributes.SelectMany(attribute => Read(root, attribute));

        public IEnumerable<string> Texts(RmSelection root) => Values(root).Select(value => TextOf(value.Node)).OfType<string>();

        public bool IsPresent(RmSelection root) => attributes.Any(attribute =>
            LinksCountAsPresent(root, attribute) || Read(root, attribute).Any(value => !IsEmpty(value.Node)));

        private static bool IsEmpty(object node) => node is "" or Element { Value: null, NullFlavour: null };

        private IReadOnlyList<RmSelection> Read(RmSelection root, ArchetypePath? attribute)
        {
            var values = run._selector.Select(root, attribute, bindings, out var unresolved);
            if (unresolved is not null)
            {
                run.Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedPath, name, location, $"the condition targetAttribute names the RM attribute '{unresolved}', which the nodes it reaches do not have", fhirPath, match.Path.Text);
            }

            return values;
        }
    }
}
