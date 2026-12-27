// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Creates web template drafts: named drafts from an identity, value content (inputs, template defaults and an
/// interval's bounds) and synthetic RM attribute nodes (design C.6, C.7). Every node is entered through
/// <see cref="Enter"/>, which checks the depth and charges the node and a unit of work.
/// </summary>
internal sealed class WebTemplateNodeFactory(
    WebTemplateGenerationContext context, WebTemplateReferences references, WebTemplateDefaultPresets defaults)
{
    /// <summary>The declared type of an interval bound whose type neither the interval nor the template gives.</summary>
    private const string OrderedValue = "DV_ORDERED";

    private static readonly string[] IntervalBounds = ["lower", "upper"];

    private int _serial;

    /// <summary>Returns the name of a synthetic node: its RM attribute with the first letter upper-cased (<c>start_time</c> is <c>Start_time</c>).</summary>
    public static string Capitalized(string attribute) =>
        attribute.Length == 0 ? attribute : string.Concat(char.ToUpper(attribute[0], CultureInfo.InvariantCulture).ToString(), attribute.AsSpan(1));

    /// <summary>Enters a node at nesting level <paramref name="depth"/>: checks the depth limit, then charges one node and one unit of work.</summary>
    public void Enter(int depth, string path)
    {
        context.EnterDepth(depth, path);
        context.ChargeNodes(1, path);
        context.ChargeWork(1, path);
    }

    public int NextSerial() => ++_serial;

    /// <summary>Returns <paramref name="inputs"/> with the template defaults for a <paramref name="rmType"/> value at <paramref name="path"/> preset.</summary>
    public IReadOnlyList<WebTemplateInput> ApplyDefaults(IReadOnlyList<WebTemplateInput> inputs, string rmType, WebTemplatePath path) =>
        defaults.Apply(inputs, rmType, path);

    /// <summary>
    /// Returns a draft named by <paramref name="name"/> (none when <see langword="null"/>), with the identity's node id,
    /// descriptions and bindings; its id comes from the name, else from <paramref name="fallbackId"/>.
    /// </summary>
    public WebTemplateDraft Draft(
        WebTemplateIdentity identity,
        WebTemplateName? name,
        string fallbackId,
        string rmType,
        string path,
        Interval<int> occurrences,
        WebTemplateNodeKind kind,
        IReadOnlyList<WebTemplateRouteStep> route)
    {
        var text = name is null ? null : context.ChargeText(name.Text, path);
        var bounds = WebTemplateBounds.Of(occurrences);
        var idSource = text ?? fallbackId;
        context.ChargeWork(WebTemplateIds.Width(idSource), path);
        return new WebTemplateDraft(
            NextSerial(), WebTemplateIds.FromName(idSource), WebTemplateRmTypes.Written(rmType), path, bounds.Min, bounds.WrittenMax, kind)
        {
            Name = text,
            LocalizedName = text is null ? null : context.ChargeText(text, path),
            NodeId = identity.NodeId,
            NameCode = name?.Code,
            LocalizedNames = name?.LocalizedNames ?? WebTemplateCollections.EmptyMap<string>(),
            LocalizedDescriptions = name is null ? WebTemplateCollections.EmptyMap<string>() : identity.Descriptions,
            Annotations = name is null ? WebTemplateCollections.EmptyMap<string>() : identity.Annotations,
            TermBindings = identity.TermBindings,
            Route = route,
        };
    }

    /// <summary>
    /// Returns the inputs of a value of <paramref name="rmType"/> constrained by <paramref name="value"/> (none when
    /// <see langword="null"/>), with the template defaults for <paramref name="path"/> preset, and an interval's bound nodes.
    /// </summary>
    public WebTemplateValueContent Value(string rmType, TemplateNode? value, CArchetypeRoot owner, WebTemplatePath path, int depth)
    {
        var built = WebTemplateInputBuilder.Build(rmType, value?.Effective, owner, path.Text, context);
        var inputs = defaults.Apply(built.Inputs, WebTemplateRmTypes.Written(rmType), path);
        var children = WebTemplateRmTypes.IsInterval(rmType) ? Bounds(rmType, value, owner, path, depth + 1) : [];
        return new WebTemplateValueContent(inputs, built.ProportionTypes, children);
    }

    /// <summary>
    /// Returns a synthetic node for each RM attribute of <paramref name="rmType"/> that <paramref name="constraint"/> leaves
    /// out (design C.7), and reports <c>unrepresented-constraint</c> at each locatable-valued attribute it requires
    /// without an object, which gets no node.
    /// </summary>
    public IEnumerable<WebTemplateDraft> SyntheticAttributes(string rmType, CObject? constraint, CArchetypeRoot owner, WebTemplatePath path, int depth)
    {
        if (WebTemplateRmTypes.Find(rmType) is not { } type)
        {
            return [];
        }

        foreach (var attribute in WebTemplateSyntheticAttributes.Unrepresented(type, constraint))
        {
            context.Warn(WebTemplatePaths.Location(path.Text, attribute), WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }

        return [.. WebTemplateSyntheticAttributes.Missing(type, constraint).Select(missing => Synthetic(rmType, missing.Attribute, missing.Constraint, owner, path, depth))];
    }

    /// <summary>
    /// Returns a synthetic node for RM attribute <paramref name="attribute"/> of a <paramref name="parentRmType"/> node:
    /// named after the attribute, with the inputs of <paramref name="declaredType"/> and, for a pathable type, its own
    /// synthetic attributes. It occurs at most once (any number of times for a container); at least once when the RM
    /// makes it mandatory or <paramref name="constraint"/>, the template's object-less constraint on it, requires it
    /// (a template only narrows the RM, so its existence never makes a mandatory attribute optional).
    /// </summary>
    public WebTemplateDraft Synthetic(
        string parentRmType,
        string attribute,
        string declaredType,
        bool mandatory,
        bool container,
        CAttribute? constraint,
        CArchetypeRoot owner,
        WebTemplatePath parentPath,
        int depth)
    {
        var path = WebTemplatePaths.Child(parentPath, attribute, predicate: null, name: null, context);
        Enter(depth, path.Text);
        var rmType = WebTemplateRmTypes.Written(declaredType);
        var content = WebTemplateRmTypes.IsPathable(rmType)
            ? new WebTemplateValueContent([], [], SyntheticChildren(rmType, owner, path, depth + 1))
            : Value(rmType, value: null, owner, path, depth);
        var min = Math.Max(mandatory ? 1 : 0, constraint is null ? 0 : WebTemplateBounds.Of(constraint.Existence).Min);
        return new WebTemplateDraft(NextSerial(), WebTemplateIds.FromName(attribute), rmType, path.Text, min, container ? -1 : 1, WebTemplateNodeKind.SyntheticAttribute)
        {
            Name = context.ChargeText(Capitalized(attribute), path.Text),
            Inputs = content.Inputs,
            ProportionTypes = content.ProportionTypes,
            Children = content.Children,
            InContext = WebTemplateSyntheticAttributes.IsInContext(parentRmType, attribute),
            Route = [new WebTemplateRouteStep(attribute, constraint, UseSite: null, Effective: null, owner, Predicate: null)],
        };
    }

    private WebTemplateDraft Synthetic(string parentRmType, RmAttributeInfo attribute, CAttribute? constraint, CArchetypeRoot owner, WebTemplatePath parentPath, int depth) =>
        Synthetic(parentRmType, attribute.Name, attribute.RmTypeName, attribute.IsMandatory, attribute.IsContainer, constraint, owner, parentPath, depth);

    private IReadOnlyList<WebTemplateNode> SyntheticChildren(string rmType, CArchetypeRoot owner, WebTemplatePath path, int depth)
    {
        var drafts = new WebTemplateDrafts();
        drafts.Nodes.AddRange(SyntheticAttributes(rmType, constraint: null, owner, path, depth));
        return WebTemplateSiblings.Finalize(rmType, drafts, context, path.Text).Nodes;
    }

    /// <summary>
    /// Returns the <c>lower</c> and <c>upper</c> nodes of an interval (design C.6): one per bound object the template gives,
    /// else a synthetic one of the bound type unless the template prohibits the bound. Other constrained interval
    /// attributes are not represented.
    /// </summary>
    private IReadOnlyList<WebTemplateNode> Bounds(string rmType, TemplateNode? interval, CArchetypeRoot owner, WebTemplatePath path, int depth)
    {
        var bounds = IntervalBounds.Select(bound => (Name: bound, Objects: interval is null ? [] : references.Alternatives(interval, bound, WebTemplatePaths.Location(path.Text, bound)))).ToArray();
        var boundType = WebTemplateRmTypes.IntervalArgument(rmType)
            ?? bounds.SelectMany(bound => bound.Objects).Select(alternative => alternative.Node.Effective.RmTypeName).FirstOrDefault()
            ?? OrderedValue;

        // A bound type cut from the interval's name is a new string, which the bound nodes and their routes carry.
        WebTemplateRmTypes.Prepare(boundType, units => context.ChargeWork((int)Math.Min(units, int.MaxValue), path.Text));
        var drafts = new WebTemplateDrafts();
        foreach (var (bound, objects) in bounds)
        {
            drafts.Nodes.AddRange(BoundNodes(rmType, interval, bound, objects, boundType, owner, path, depth));
        }

        foreach (var attribute in interval?.Effective.Children.Where(attribute => !IntervalBounds.Contains(attribute.RmAttributeName)) ?? [])
        {
            context.Warn(WebTemplatePaths.Location(path.Text, attribute.RmAttributeName), WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }

        return WebTemplateSiblings.Finalize(rmType, drafts, context, path.Text).Nodes;
    }

    /// <summary>Returns the nodes of one bound: one per object, else a synthetic one taking the bound's object-less constraint, none when that prohibits it.</summary>
    private WebTemplateDraft[] BoundNodes(
        string rmType,
        TemplateNode? interval,
        string bound,
        IReadOnlyList<(CAttribute Attribute, TemplateNode Node)> objects,
        string boundType,
        CArchetypeRoot owner,
        WebTemplatePath path,
        int depth)
    {
        if (objects.Count > 0)
        {
            return [.. objects.Select(alternative => Bound(bound, alternative.Attribute, alternative.Node, path, depth))];
        }

        var constraint = interval?.Effective.FindAttributes(bound) is [var declared, ..] ? declared : null;
        return constraint is not null && WebTemplateBounds.Of(constraint.Existence).Max == 0
            ? []
            : [Synthetic(rmType, bound, boundType, mandatory: false, container: false, constraint, owner, path, depth)];
    }

    private WebTemplateDraft Bound(string bound, CAttribute attribute, TemplateNode node, WebTemplatePath intervalPath, int depth)
    {
        var path = WebTemplatePaths.Child(intervalPath, bound, predicate: null, name: null, context);
        Enter(depth, path.Text);
        var rmType = node.Effective.RmTypeName;
        var content = Value(rmType, node, node.Archetype, path, depth);
        return new WebTemplateDraft(NextSerial(), bound, WebTemplateRmTypes.Written(rmType), path.Text, 0, 1, WebTemplateNodeKind.Archetyped)
        {
            NodeId = string.Empty,
            Inputs = content.Inputs,
            ProportionTypes = content.ProportionTypes,
            Children = content.Children,
            Route = [new WebTemplateRouteStep(bound, attribute, node.UseSite, node.Effective, node.Archetype, Predicate: null)],
        };
    }
}
