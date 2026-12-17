// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The action's <c>ism_transition</c> node (design C.8): one context node over every <c>ISM_TRANSITION</c> alternative,
/// with <c>careflow_step</c>, <c>current_state</c> and <c>transition</c> children whose code lists unite the alternatives'.
/// Each careflow step lists the current states it applies in.
/// </summary>
internal sealed class WebTemplateIsmTransition(WebTemplateGenerationContext context, WebTemplateReferences references, WebTemplateNodeFactory factory)
{
    private const string Attribute = "ism_transition";
    private const string CareflowStep = "careflow_step";
    private const string CurrentState = "current_state";
    private const string Transition = "transition";
    private const string CodedText = "DV_CODED_TEXT";

    private static readonly (string Name, int Min)[] Parts = [(CareflowStep, 0), (CurrentState, 1), (Transition, 0)];

    /// <summary>Returns the <c>ism_transition</c> node of the action <paramref name="action"/> at <paramref name="actionPath"/>.</summary>
    public WebTemplateDraft Build(TemplateNode action, WebTemplatePath actionPath, int depth)
    {
        var ismPath = WebTemplatePaths.Child(actionPath, Attribute, predicate: null, name: null, context);
        var path = ismPath.Text;
        factory.Enter(depth, path);
        var transitions = references.Alternatives(action, Attribute, path);
        ReportOtherAttributes(transitions, path);
        var drafts = new WebTemplateDrafts();
        foreach (var (name, min) in Parts)
        {
            drafts.Nodes.Add(Part(name, min, transitions, action.Archetype, ismPath, depth + 1));
        }

        var declared = RmTypeRegistry.Get("ACTION").FindAttribute(Attribute)!;
        var constraint = action.Effective.FindAttributes(Attribute) is [var first, ..] ? first : null;
        var children = WebTemplateSiblings.Finalize("ISM_TRANSITION", drafts, context, path);
        return new WebTemplateDraft(
            factory.NextSerial(), Attribute, "ISM_TRANSITION", path, declared.IsMandatory ? 1 : 0, declared.IsContainer ? -1 : 1, WebTemplateNodeKind.SyntheticAttribute)
        {
            Name = context.ChargeText(WebTemplateNodeFactory.Capitalized(Attribute), path),
            Children = children.Nodes,
            InContext = true,
            Route = [new WebTemplateRouteStep(Attribute, constraint, UseSite: null, Effective: null, action.Archetype, Predicate: null)],
        };
    }

    private WebTemplateDraft Part(string name, int min, IReadOnlyList<(CAttribute Attribute, TemplateNode Node)> transitions, CArchetypeRoot owner, WebTemplatePath ismPath, int depth)
    {
        var path = WebTemplatePaths.Child(ismPath, name, predicate: null, name: null, context).Text;
        factory.Enter(depth, path);
        return new WebTemplateDraft(factory.NextSerial(), name, CodedText, path, min, 1, WebTemplateNodeKind.SyntheticAttribute)
        {
            Name = context.ChargeText(WebTemplateNodeFactory.Capitalized(name), path),
            Inputs = Inputs(name, transitions, owner, path),
            InContext = true,
            Route = [new WebTemplateRouteStep(name, Constraint: null, UseSite: null, Effective: null, owner, Predicate: null)],
        };
    }

    /// <summary>
    /// Returns the coded text inputs of <paramref name="part"/> over all transitions: the union of their listed codes (each
    /// careflow step with its current states), or the inputs of an unconstrained coded text when no transition constrains it.
    /// Transitions that constrain it in different forms cannot be united; the first one's inputs are kept and the rest reported.
    /// </summary>
    private IReadOnlyList<WebTemplateInput> Inputs(string part, IReadOnlyList<(CAttribute Attribute, TemplateNode Node)> transitions, CArchetypeRoot owner, string path)
    {
        var constrained = new List<(WebTemplateInput[] Inputs, string? States)>();
        foreach (var (_, transition) in transitions)
        {
            foreach (var (_, value) in references.Alternatives(transition, part, path))
            {
                var inputs = WebTemplateCodedInputs.CodedText(value.Effective, owner, path, context, openList: false);
                constrained.Add((inputs, part == CareflowStep ? CurrentStates(transition, path) : null));
            }
        }

        if (constrained.Count == 0)
        {
            return WebTemplateCodedInputs.CodedText(null, owner, path, context, openList: false);
        }

        if (constrained.All(alternative => alternative.Inputs is [{ List.Count: > 0 }]))
        {
            return [Union(constrained, path)];
        }

        if (constrained.Count > 1)
        {
            context.Warn(path, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }

        return constrained[0].Inputs;
    }

    /// <summary>Unites the listed codes in template order; a careflow step listed by several transitions gets all their states.</summary>
    private WebTemplateInput Union(List<(WebTemplateInput[] Inputs, string? States)> constrained, string path)
    {
        var items = new List<WebTemplateInputValue>();
        var states = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (inputs, transitionStates) in constrained)
        {
            foreach (var item in inputs[0].List)
            {
                context.ChargeWork(1, path);
                if (!states.TryGetValue(item.Value, out var itemStates))
                {
                    items.Add(item);
                    states[item.Value] = itemStates = [];
                }

                if (transitionStates is not null && !itemStates.Contains(transitionStates, StringComparer.Ordinal))
                {
                    itemStates.Add(transitionStates);
                }
            }
        }

        var list = items.Select(item => states[item.Value] is { Count: > 0 } itemStates
            ? item.WithCurrentStates(context.ChargeText(string.Join(',', itemStates), path))
            : item);
        return constrained[0].Inputs[0].With(list: [.. list]);
    }

    /// <summary>Returns the comma-joined <c>current_state</c> codes of <paramref name="transition"/>, or <see langword="null"/> when it lists none.</summary>
    private string? CurrentStates(TemplateNode transition, string path)
    {
        var codes = references.Alternatives(transition, CurrentState, path)
            .SelectMany(state => state.Node.Effective.FindAttributes("defining_code"))
            .SelectMany(attribute => attribute.Children)
            .OfType<CCodePhrase>()
            .SelectMany(phrase => phrase.CodeList)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return codes.Length == 0 ? null : string.Join(',', codes);
    }

    private void ReportOtherAttributes(IReadOnlyList<(CAttribute Attribute, TemplateNode Node)> transitions, string path)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in transitions.SelectMany(transition => transition.Node.Effective.Children))
        {
            context.ChargeWork(1, path);
            if (attribute.RmAttributeName is not (CareflowStep or CurrentState or Transition) && reported.Add(attribute.RmAttributeName))
            {
                context.Warn(path + "/" + attribute.RmAttributeName, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
            }
        }
    }
}
