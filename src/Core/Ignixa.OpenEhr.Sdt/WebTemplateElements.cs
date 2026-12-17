// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The element rules (design C.3): an element with one value alternative collapses into a value node, coded text
/// beside text merges into one coded node with an <c>other</c> input, and any other element keeps its node with one
/// choice child per value type (every data value type when the value is unconstrained, none when it is prohibited).
/// </summary>
internal sealed class WebTemplateElements(WebTemplateGenerationContext context, WebTemplateReferences references, WebTemplateNodeFactory factory)
{
    private const string Value = "value";

    /// <summary>The data value types an unconstrained element value offers, in the order the choices are written.</summary>
    private static readonly string[] AnyValueTypes =
    [
        "DV_TEXT", "DV_CODED_TEXT", "DV_MULTIMEDIA", "DV_PARSABLE", "DV_STATE", "DV_BOOLEAN", "DV_IDENTIFIER", "DV_URI", "DV_EHR_URI",
        "DV_DURATION", "DV_QUANTITY", "DV_COUNT", "DV_PROPORTION", "DV_DATE_TIME", "DV_TIME", "DV_ORDINAL", "DV_DATE",
    ];

    private static readonly Interval<int> Choice = new(0, true, 1, true);

    /// <summary>Returns the node of the element <paramref name="element"/>, already entered by the caller at <paramref name="depth"/>.</summary>
    /// <param name="element">The element constraint.</param>
    /// <param name="identity">The element's identity.</param>
    /// <param name="name">The name this node is generated under.</param>
    /// <param name="step">The element's route step.</param>
    /// <param name="path">The element's path.</param>
    /// <param name="depth">The element's nesting level.</param>
    /// <param name="inContext">Whether the node is context.</param>
    public WebTemplateDraft Build(
        TemplateNode element, WebTemplateIdentity identity, WebTemplateName? name, WebTemplateRouteStep step, WebTemplatePath path, int depth, bool inContext)
    {
        ReportOtherAttributes(element, path.Text);
        var values = references.Alternatives(element, Value, WebTemplatePaths.Location(path.Text, Value));
        var prohibited = values.Count == 0 && element.Effective.FindAttributes(Value) is { Count: > 0 } declared
            && declared.All(attribute => WebTemplateBounds.Of(attribute.Existence).Max == 0);
        var draft = values switch
        {
            [var single] => Collapsed(element, identity, name, step, single, path, depth),
            [var first, var second] when IsCodedTextOrText(first.Node, second.Node) => Merged(element, identity, name, step, first, second, path),
            _ => WithChoices(element, identity, name, step, values, prohibited, path, depth),
        };
        return draft with { InContext = inContext };
    }

    private static bool IsCodedTextOrText(TemplateNode first, TemplateNode second) =>
        (first.Effective.RmTypeName, second.Effective.RmTypeName) is ("DV_CODED_TEXT", "DV_TEXT") or ("DV_TEXT", "DV_CODED_TEXT");

    private static WebTemplateRouteStep ValueStep(CAttribute? attribute, TemplateNode? value, CArchetypeRoot owner) =>
        new(Value, attribute, value?.UseSite, value?.Effective, owner, Predicate: null);

    private static string ChoiceId(string rmType) =>
        WebTemplateIds.FromName((rmType.StartsWith("DV_", StringComparison.Ordinal) ? rmType[3..] : rmType) + "_" + Value);

    private WebTemplateDraft Collapsed(
        TemplateNode element, WebTemplateIdentity identity, WebTemplateName? name, WebTemplateRouteStep step, (CAttribute Attribute, TemplateNode Node) value, WebTemplatePath path, int depth)
    {
        var valuePath = WebTemplatePaths.Child(path, Value, predicate: null, name: null, context);
        var rmType = value.Node.Effective.RmTypeName;
        var valueStep = ValueStep(value.Attribute, value.Node, element.Archetype);
        var content = factory.Value(rmType, value.Node, element.Archetype, valuePath, depth);
        return factory.Draft(identity, name, Value, rmType, valuePath.Text, element.Occurrences, WebTemplateNodeKind.ElementValue, [step, valueStep]) with
        {
            Inputs = content.Inputs,
            ProportionTypes = content.ProportionTypes,
            Children = content.Children,
            ValueBranches = [valueStep],
        };
    }

    private WebTemplateDraft Merged(
        TemplateNode element,
        WebTemplateIdentity identity,
        WebTemplateName? name,
        WebTemplateRouteStep step,
        (CAttribute Attribute, TemplateNode Node) first,
        (CAttribute Attribute, TemplateNode Node) second,
        WebTemplatePath path)
    {
        const string coded = "DV_CODED_TEXT";
        var valuePath = WebTemplatePaths.Child(path, Value, predicate: null, name: null, context);
        var (codedValue, textValue) = first.Node.Effective.RmTypeName == coded ? (first.Node, second.Node) : (second.Node, first.Node);
        var built = WebTemplateInputBuilder.BuildCodedTextOrText(codedValue.Effective, textValue.Effective, element.Archetype, valuePath.Text, context);
        return factory.Draft(identity, name, Value, coded, valuePath.Text, element.Occurrences, WebTemplateNodeKind.ElementValue, [step, ValueStep(first.Attribute, first.Node, element.Archetype)]) with
        {
            Inputs = factory.ApplyDefaults(built.Inputs, coded, valuePath),
            ValueBranches = [ValueStep(first.Attribute, first.Node, element.Archetype), ValueStep(second.Attribute, second.Node, element.Archetype)],
        };
    }

    /// <summary>
    /// Returns the element kept with one choice child per value alternative; with no alternatives, one per data value type
    /// when the value is unconstrained, and none when the template prohibits it.
    /// </summary>
    private WebTemplateDraft WithChoices(
        TemplateNode element,
        WebTemplateIdentity identity,
        WebTemplateName? name,
        WebTemplateRouteStep step,
        IReadOnlyList<(CAttribute Attribute, TemplateNode Node)> values,
        bool prohibited,
        WebTemplatePath path,
        int depth)
    {
        var valuePath = WebTemplatePaths.Child(path, Value, predicate: null, name: null, context);
        var valueAttribute = element.Effective.FindAttributes(Value) is [var declared, ..] ? declared : null;
        IEnumerable<(CAttribute? Attribute, TemplateNode? Node, string RmType)> choices = (values.Count, prohibited) switch
        {
            (0, true) => [],
            (0, false) => AnyValueTypes.Select(rmType => (valueAttribute, (TemplateNode?)null, rmType)),
            _ => values.Select(value => ((CAttribute?)value.Attribute, (TemplateNode?)value.Node, value.Node.Effective.RmTypeName)),
        };
        var drafts = new WebTemplateDrafts();
        foreach (var (attribute, value, rmType) in choices)
        {
            factory.Enter(depth + 1, valuePath.Text);
            var valueStep = ValueStep(attribute, value, element.Archetype);
            var content = factory.Value(rmType, value, element.Archetype, valuePath, depth + 1);
            drafts.Nodes.Add(factory.Draft(identity, name, Value, rmType, valuePath.Text, Choice, WebTemplateNodeKind.ElementChoice, [valueStep]) with
            {
                IdSource = ChoiceId(rmType),
                TermBindings = WebTemplateCollections.EmptyMap<WebTemplateTermBinding>(),
                Inputs = content.Inputs,
                ProportionTypes = content.ProportionTypes,
                Children = content.Children,
                ValueBranches = [valueStep],
            });
        }

        var children = WebTemplateSiblings.Finalize(element.Effective.RmTypeName, drafts, context, path.Text);
        return factory.Draft(identity, name, element.Effective.RmTypeName, element.Effective.RmTypeName, path.Text, element.Occurrences, WebTemplateNodeKind.Archetyped, [step]) with
        {
            Children = children.Nodes,
        };
    }

    /// <summary>Reports the element's constrained attributes other than its name and value, which the web template does not represent.</summary>
    private void ReportOtherAttributes(TemplateNode element, string path)
    {
        foreach (var attribute in element.Effective.Children.Where(attribute => attribute.RmAttributeName is not ("name" or Value)))
        {
            context.ChargeWork(1, path);
            context.Warn(WebTemplatePaths.Location(path, attribute.RmAttributeName), WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }
    }
}
