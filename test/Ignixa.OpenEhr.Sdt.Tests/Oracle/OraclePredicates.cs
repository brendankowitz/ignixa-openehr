// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// The named conditions that the rules of <c>oracle-differences.json</c> use (<see cref="OracleRule.Where"/>). Each one
/// is narrow: it accepts exactly the shape its README divergence describes, checked on both values and, where needed,
/// on the aligned nodes and the OPT. "Ours" is this generator's side, "oracle" the EHRbase capture.
/// </summary>
internal static partial class OraclePredicates
{
    private const string MalformedXsiNamespace = "\"http //www.w3.org/2001/XMLSchema-instance\"";

    private static readonly string[] DurationFields = ["year", "month", "week", "day", "hour", "minute", "second"];

    private static readonly Dictionary<string, Func<OracleDifference, bool>> Conditions = new(StringComparer.Ordinal)
    {
        ["ours-suffix-one-below"] = OursSuffixOneBelow,
        ["root-named-after-template-id"] = RootNamedAfterTemplateId,
        ["root-path-empty"] = d => d.OurNode!.Parent is null && Text(d.Ours) is { Length: 0 },
        ["attribute-name-capitalized"] = AttributeNameCapitalized,
        ["attribute-name-on-non-locatable"] = d => d.OurNode!.NodeId is { Length: 0 } && Text(d.Oracle) == Attribute(d.OracleNode!),
        ["empty-node-id-without-name"] = d => Text(d.Ours) is { Length: 0 } && d.OurNode!.Json["name"] is null,
        ["openehr-code"] = d => Text(OurInput(d)?["terminology"]) == "openehr",
        ["term-comment"] = d => d.Oracle is JsonObject { Count: 1 } annotations && Text(annotations["comment"]) is not null,
        ["name-predicate-syntax"] = NamePredicateSyntax,
        ["name-predicate-added"] = NamePredicateAdded,
        ["same-order-of-archetyped-children"] = SameOrderOfArchetypedChildren,
        ["in-context-below-unconstrained-node"] = InContextBelowUnconstrainedNode,
        ["careflow-step-min"] = d => d.OurNode!.AqlPath.EndsWith("/ism_transition/careflow_step", StringComparison.Ordinal) && Number(d.Ours) == 0 && Number(d.Oracle) == 1,
        ["local-terminology"] = d => Text(d.Oracle) == "local",
        ["current-states-joined"] = CurrentStatesJoined,
        ["careflow-step-of-unconstrained-transition"] = CareflowStepOfUnconstrainedTransition,
        ["instruction-details-of-action"] = InstructionDetailsOfAction,
        ["interval-bound-min"] = IntervalBoundMin,
        ["choice-min"] = ChoiceMin,
        ["unit-without-rows"] = d => d.Member.Keys is ["unit"] && Text(d.Ours) == "TEXT" && Text(d.Oracle) == "CODED_TEXT" && OracleInput(d)?["list"] is null,
        ["string-pattern"] = d => d.OurNode!.RmType == "STRING" && d.Ours is JsonObject { Count: 1 } validation && Text(validation["pattern"]) is not null,
        ["duration-range-unsplit"] = DurationRangeUnsplit,
        ["duration-pattern-fields"] = DurationPatternFields,
        ["malformed-xsi-namespace"] = MalformedNamespace,
    };

    public static IReadOnlyCollection<string> Names => Conditions.Keys;

    public static bool Evaluate(string name, OracleDifference difference) => Conditions[name](difference);

    // EHRbase numbers the second sibling `base2`; this generator writes `base_1` (Simplified Formats 4.2.1).
    private static bool OursSuffixOneBelow(OracleDifference difference) =>
        SuffixedId().Match(Text(difference.Ours) ?? string.Empty) is { Success: true } match
        && Text(difference.Oracle) == match.Groups["base"].Value + (int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);

    // The root's id and default-language names: ours from the template id, EHRbase's from its own root name (the archetype term).
    private static bool RootNamedAfterTemplateId(OracleDifference difference)
    {
        if (difference.OurNode!.Parent is not null || Text(difference.OracleNode!.Json["name"]) is not { } oracleName)
        {
            return false;
        }

        var templateId = difference.Case.TemplateId;
        if (difference.Member.ToString() == "id")
        {
            return Text(difference.Ours) == WebTemplateIds.FromName(templateId) && Text(difference.Oracle) == WebTemplateIds.FromName(oracleName);
        }

        var defaultLanguageOrNoKey = difference.Member.Keys.Count == 0 || difference.Member.Keys is [var language] && language == difference.Case.DefaultLanguage;
        return defaultLanguageOrNoKey && Text(difference.Ours) == templateId && Text(difference.Oracle) == oracleName;
    }

    private static bool AttributeNameCapitalized(OracleDifference difference) =>
        difference.OurNode!.NodeId is null
        && Text(difference.Oracle) is [var first, .. var rest] oracle
        && oracle == Attribute(difference.OracleNode!)
        && Text(difference.Ours) == char.ToUpperInvariant(first) + rest;

    private static bool NamePredicateSyntax(OracleDifference difference) =>
        Text(difference.Ours) is { } ours && Text(difference.Oracle) is { } oracle
        && ours == OraclePath.Parse(ours).Canonical
        && ours == OraclePath.Parse(oracle).Canonical;

    private static bool NamePredicateAdded(OracleDifference difference)
    {
        if (Text(difference.Ours) is not { } ours || Text(difference.Oracle) is not { } oracle)
        {
            return false;
        }

        var ourPath = OraclePath.Parse(ours);
        var oraclePath = OraclePath.Parse(oracle);
        return ours == ourPath.Canonical && ourPath.Canonical != oraclePath.Canonical && ourPath.IsNarrowedBy(oraclePath);
    }

    // The children that carry an at-code or archetype id are in the same order on both sides; only nodes without one
    // (RM attribute nodes and non-locatable constrained nodes) are placed differently.
    private static bool SameOrderOfArchetypedChildren(OracleDifference difference)
    {
        var archetyped = difference.OurNode!.Children.Where(child => !string.IsNullOrEmpty(child.NodeId)).Select(child => child.Id).ToHashSet(StringComparer.Ordinal);
        return Ids(difference.Ours).Where(archetyped.Contains).SequenceEqual(Ids(difference.Oracle).Where(archetyped.Contains), StringComparer.Ordinal);
    }

    // EHRbase sets inContext only on the children of nodes the OPT constrains, and on an ism_transition node only when the
    // OPT constrains it; this generator sets it by RM type wherever the parent comes from.
    private static bool InContextBelowUnconstrainedNode(OracleDifference difference)
    {
        var node = difference.OurNode!;
        return difference.Ours is JsonValue value && value.TryGetValue<bool>(out var inContext) && inContext
            && !IsMalformed(difference.Case)
            && (!IsConstrained(difference.Case, node.Parent!) || (node.RmType == "ISM_TRANSITION" && !IsConstrained(difference.Case, node)));
    }

    private static bool CurrentStatesJoined(OracleDifference difference) =>
        Text(difference.Ours) is { } ours
        && difference.Oracle is JsonArray states
        && states.All(state => Text(state) is not null)
        && ours == string.Join(',', states.Select(state => Text(state)).Distinct(StringComparer.Ordinal));

    private static bool CareflowStepOfUnconstrainedTransition(OracleDifference difference) =>
        difference.OurNode is { RmType: "DV_CODED_TEXT", Parent: { RmType: "ISM_TRANSITION" } transition } step
        && step.AqlPath == transition.AqlPath + "/careflow_step"
        && !IsConstrained(difference.Case, transition);

    private static bool InstructionDetailsOfAction(OracleDifference difference) =>
        difference.OracleNode is { Parent: { RmType: "ACTION" } action } node
        && ((node.RmType == "STRING" && node.AqlPath == action.AqlPath + "/instruction_details/activity_id")
            || (node.RmType == "LOCATABLE_REF" && node.AqlPath == action.AqlPath + "/instruction_details/instruction_id"));

    private static bool IntervalBoundMin(OracleDifference difference) =>
        difference.OurNode is { Parent: { } interval } bound
        && interval.RmType.StartsWith("DV_INTERVAL<", StringComparison.Ordinal)
        && (bound.AqlPath == interval.AqlPath + "/lower" || bound.AqlPath == interval.AqlPath + "/upper")
        && Number(difference.Ours) == 0 && Number(difference.Oracle) == 1;

    private static bool ChoiceMin(OracleDifference difference) =>
        difference.OurNode is { Parent: { RmType: "ELEMENT" } element } choice
        && choice.AqlPath == element.AqlPath + "/value"
        && Number(difference.Ours) == 0 && Number(difference.Oracle) == 1;

    // This generator gives a duration input `>= 0` and warns about an OPT range; EHRbase splits the range over the fields.
    private static bool DurationRangeUnsplit(OracleDifference difference) =>
        difference.OurNode!.RmType == "DV_DURATION"
        && OurInput(difference)?["validation"] is JsonObject validation
        && JsonNode.DeepEquals(validation, JsonNode.Parse("""{"range":{"minOp":">=","min":0}}"""));

    private static bool DurationPatternFields(OracleDifference difference) =>
        difference.OurNode!.RmType == "DV_DURATION"
        && difference.Ours is JsonArray { Count: > 0 } inputs
        && inputs.All(input => Text(input?["type"]) == "INTEGER" && DurationFields.Contains(Text(input?["suffix"])));

    // EHRbase does not see the typed constraints of an OPT whose xsi namespace is malformed, so a difference at a node the
    // OPT constrains (or directly below one) comes from a constraint only this generator reads.
    private static bool MalformedNamespace(OracleDifference difference) =>
        IsMalformed(difference.Case)
        && difference.OurNode is { } node
        && (IsConstrained(difference.Case, node) || (node.Parent is { } parent && IsConstrained(difference.Case, parent)));

    private static bool IsMalformed(OracleCase oracleCase) => oracleCase.OptText.Contains(MalformedXsiNamespace, StringComparison.Ordinal);

    private static bool IsConstrained(OracleCase oracleCase, OracleTreeNode node) =>
        node.Parent is null || oracleCase.Template.FindByPath(node.Path.WithoutNames).Count > 0;

    private static string Attribute(OracleTreeNode node) => node.Path.Segments[^1].Attribute;

    private static JsonObject? OurInput(OracleDifference difference) => Input(difference.OurNode, difference.Member);

    private static JsonObject? OracleInput(OracleDifference difference) => Input(difference.OracleNode, difference.Member);

    // The input that a member such as inputs[code].list[433].label is inside of.
    private static JsonObject? Input(OracleTreeNode? node, OracleMember member) =>
        member.Keys is [var suffix, ..]
            ? node?.Json["inputs"]?.AsArray().OfType<JsonObject>().FirstOrDefault(input => (Text(input["suffix"]) ?? string.Empty) == suffix)
            : null;

    private static IEnumerable<string> Ids(JsonNode? ids) => ids is JsonArray array ? array.Select(id => Text(id) ?? string.Empty) : [];

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static long? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var number) ? number : null;

    [GeneratedRegex("^(?<base>.+)_(?<n>[1-9][0-9]{0,8})$")]
    private static partial Regex SuffixedId();
}
