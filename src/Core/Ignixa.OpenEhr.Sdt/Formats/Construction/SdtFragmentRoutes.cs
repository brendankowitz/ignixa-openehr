// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Construction;

/// <summary>
/// Keeps a whole-occurrence fragment on its template routes (design section 6, canonical fragments: "no escape from
/// ... extra unmatched structure"). Every element of an attribute a child route passes is matched as the emitter
/// matches fields (<see cref="SdtRouteMatch"/>): an occurrence of one child node or a level the template collapses;
/// every LOCATABLE matched keeps its route's node id and admits only archetype details that keep the route's identity.
/// An object no route reaches (the web template retains only what fields can address) is admitted only where the
/// operational template itself admits it, and its subtree is checked against what admitted it:
/// <list type="bullet">
/// <item>the one child constraint of its node id and RM type, whose identity it keeps, and below it that constraint's
/// attributes (internal references resolved); same-id children no route told apart by name refuse it;</item>
/// <item>an archetype slot whose include and exclude assertions admit its archetype id (only the
/// <c>archetype_id/value matches {/pattern/}</c> form, which template validation evaluates; any other is
/// <c>unsupported-template</c>);</item>
/// <item>an attribute the constraint leaves open, as everything below a slot filler or an open attribute is: the template
/// constrains no archetype there, so an archetype root there may claim no template and no archetype id but its own
/// node id.</item>
/// </list>
/// A non-locatable object follows the one child constraint of its RM type, else is open; data values are leaves. Every
/// ELEMENT's null flavour must be one its field admits. Unlike the emitter it does not require what only fields need
/// (list order, derived names of collapsed levels, every member accounted): that is what the fragment carries.
/// Iterative, each object, element and attribute charged as work.
/// </summary>
internal sealed class SdtFragmentRoutes(SdtRouteMatch match, OperationalTemplate source, SdtLedger ledger)
{
    private const string ArchetypeDetails = SdtRmAttributes.ArchetypeDetails;
    private const string UnsupportedConstraint = "unsupported-constraint";

    /// <summary>
    /// Checks <paramref name="fragment"/>, an occurrence of <paramref name="node"/> reached by <paramref name="step"/> at
    /// <paramref name="path"/>, each refusal at the RM path of the offending member. An identity change is refused
    /// <c>template-mismatch</c>. An object the template does not admit is refused <c>template-mismatch</c> when
    /// <paramref name="reading"/>, else <c>unrepresentable</c>. An ELEMENT null flavour outside the openEHR null flavours
    /// (<see cref="SdtNullFlavours"/>), which its <c>_null_flavour</c> field would refuse, is refused <c>invalid-value</c>
    /// when reading, else <c>unrepresentable</c>: a fragment is no way around a field's check.
    /// </summary>
    public void Check(object fragment, WebTemplateNode node, WebTemplateRouteStep step, SdtRmPathNode path, bool reading, int? ordinal)
    {
        var refuse = new Refusal(reading, ordinal);
        var pending = new Stack<Frame>();
        pending.Push(new RouteFrame(fragment, path, Routes(node), step));
        var children = new List<Frame>();
        while (pending.TryPop(out Frame? frame))
        {
            ledger.ChargeWork(1);
            if (frame.Value is Element { NullFlavour: { } flavour } && !SdtNullFlavours.IsFlavour(flavour))
            {
                throw refuse.Flavour(frame.Path.Then(SdtRmAttributes.NullFlavour));
            }

            if (!RmTypeRegistry.TryGetByClrType(frame.Value.GetType(), out RmTypeInfo? info))
            {
                continue;
            }

            children.Clear();
            if (frame is RouteFrame routed)
            {
                Routed(routed, info, refuse, children);
            }
            else
            {
                ledger.ChargeWork(info.Attributes.Count);
                foreach (RmAttributeInfo attribute in info.Attributes)
                {
                    Members(frame, attribute, ((ConstraintFrame)frame).Constraint, refuse, children);
                }
            }

            for (int index = children.Count - 1; index >= 0; index--)
            {
                pending.Push(children[index]);
            }
        }
    }

    /// <summary>
    /// Checks an object a route reaches: its identity, then each element of an attribute a route passes by matching it,
    /// and every other member by the operational template (<see cref="Admit"/>).
    /// </summary>
    private void Routed(RouteFrame frame, RmTypeInfo info, Refusal refuse, List<Frame> children)
    {
        if (frame.Value is Locatable locatable)
        {
            if (locatable.ArchetypeNodeId != SdtLocatableIdentity.NodeId(source, frame.Step))
            {
                throw refuse.Mismatch(frame.Path);
            }

            if (locatable.ArchetypeDetails is { } details && !SdtLocatableIdentity.KeepsIdentity(source, details, SdtLocatableIdentity.Details(source, frame.Step), isRoot: false))
            {
                throw refuse.Mismatch(frame.Path.Then(ArchetypeDetails));
            }
        }

        TemplateNode? owner = Owner(frame.Step);
        var routed = new HashSet<string>(StringComparer.Ordinal);

        // Grouping hashes every route's attribute, collapsed frames' included, populated or not: paid first (R40e C005).
        ledger.ChargeWork(frame.Routes.Count);
        foreach (IGrouping<string, (WebTemplateNode Node, int Step)> group in frame.Routes.GroupBy(route => route.Node.Route[route.Step].Attribute, StringComparer.Ordinal))
        {
            if (info.FindAttribute(group.Key) is not { } attribute)
            {
                continue;
            }

            routed.Add(group.Key);
            if (attribute.Get(frame.Value) is not { } member)
            {
                continue;
            }

            (WebTemplateNode Node, int Step)[] candidates = [.. group];
            IEnumerable elements = attribute.IsContainer ? (IEnumerable)member : new[] { member };
            int position = 0;
            foreach (object? element in elements)
            {
                ledger.ChargeWork(1 + candidates.Length);
                SdtRmPathNode elementPath = frame.Path.Then(group.Key, attribute.IsContainer ? position++ : null);
                if (TryMatch(element, candidates, elementPath, out Frame? next))
                {
                    if (next is not null)
                    {
                        children.Add(next);
                    }
                }
                else if (element is null)
                {
                    throw refuse.Off(elementPath);
                }
                else if (Admit(owner, group.Key, element, elementPath, refuse) is { } admitted)
                {
                    children.Add(admitted);
                }
            }
        }

        ledger.ChargeWork(info.Attributes.Count);
        foreach (RmAttributeInfo attribute in info.Attributes)
        {
            if (!routed.Contains(attribute.Name))
            {
                Members(frame, attribute, owner, refuse, children);
            }
        }
    }

    /// <summary>Admits each member of <paramref name="attribute"/> of <paramref name="frame"/>'s object under <paramref name="owner"/>.</summary>
    private void Members(Frame frame, RmAttributeInfo attribute, TemplateNode? owner, Refusal refuse, List<Frame> children)
    {
        if (attribute.Get(frame.Value) is not { } member)
        {
            return;
        }

        if (!attribute.IsContainer)
        {
            if (Admit(owner, attribute.Name, member, frame.Path.Then(attribute.Name), refuse) is { } admitted)
            {
                children.Add(admitted);
            }

            return;
        }

        int position = 0;
        foreach (object? item in member is IDictionary dictionary ? dictionary.Values : (IEnumerable)member)
        {
            ledger.ChargeWork(1);
            if (item is not null && Admit(owner, attribute.Name, item, frame.Path.Then(attribute.Name, position), refuse) is { } admitted)
            {
                children.Add(admitted);
            }

            position++;
        }
    }

    /// <summary>
    /// Matches an element as the emitter does: an occurrence of the one child node it is, continued as
    /// <paramref name="next"/> when that node is a structure or an element (a value node ends the walk), or a collapsed
    /// level all fitting routes pass through. False when it is neither.
    /// </summary>
    private bool TryMatch(object? element, (WebTemplateNode Node, int Step)[] candidates, SdtRmPathNode path, out Frame? next)
    {
        next = null;
        if (element is null)
        {
            return false;
        }

        RmTypeRegistry.TryGetByClrType(element.GetType(), out RmTypeInfo? info);
        (WebTemplateNode Node, int Step)[] fitting = [.. candidates.Where(route => match.Fits(route.Node.Route[route.Step], element, info))];
        (WebTemplateNode Node, int Step)[] occurrences = [.. fitting.Where(route => route.Step == SdtRmPath.ObjectStep(route.Node))];
        if (occurrences.Length == fitting.Length && match.Choose(occurrences, element, info) is { } node)
        {
            if (node.Kind == WebTemplateNodeKind.ElementValue || (node.Kind != WebTemplateNodeKind.ElementChoice && SdtRmAttributes.IsStructural(node.RmType)))
            {
                next = new RouteFrame(element, path, Routes(node), node.Route[SdtRmPath.ObjectStep(node)]);
            }

            return true;
        }

        if (occurrences.Length == 0 && fitting.Length > 0 && info is not null)
        {
            WebTemplateRouteStep step = fitting[0].Node.Route[fitting[0].Step];
            if (fitting.All(route => SdtRouteMatch.SameStep(route.Node.Route[route.Step], step)))
            {
                next = new RouteFrame(element, path, [.. fitting.Select(route => (route.Node, route.Step + 1))], step);
                return true;
            }
        }

        return false;
    }

    /// <summary>The routes of <paramref name="node"/>'s children, each from its first step, paid before they are projected; none below an element.</summary>
    private List<(WebTemplateNode Node, int Step)> Routes(WebTemplateNode node)
    {
        if (node.Kind == WebTemplateNodeKind.ElementValue)
        {
            return [];
        }

        ledger.ChargeWork(node.Children.Count);
        return [.. node.Children.Select(child => (child, 0))];
    }

    /// <summary>The constraint of the object <paramref name="step"/> reaches, or <see langword="null"/> (open) for a synthetic attribute.</summary>
    private TemplateNode? Owner(WebTemplateRouteStep step) =>
        step.Effective is { } effective ? TemplateNode.Direct(effective, step.OwningRoot ?? source.Definition) : null;

    /// <summary>
    /// Admits <paramref name="element"/>, a member of <paramref name="attribute"/> of an object constrained by
    /// <paramref name="owner"/> (<see langword="null"/>: open) that no route reaches, and returns the frame that checks
    /// its subtree, or <see langword="null"/> for a data value or a primitive (a leaf). A prohibited attribute (existence
    /// 0..0) admits nothing.
    /// </summary>
    private ConstraintFrame? Admit(TemplateNode? owner, string attribute, object element, SdtRmPathNode path, Refusal refuse)
    {
        if (element is DataValue || !RmTypeRegistry.TryGetByClrType(element.GetType(), out RmTypeInfo? info))
        {
            return null;
        }

        IReadOnlyList<CAttribute> constraints = owner?.Effective.FindAttributes(attribute) ?? [];
        if (owner is null || constraints.Count == 0)
        {
            return Open(element, path, refuse);
        }

        List<TemplateNode> nodes = Children(owner, constraints, path, refuse);
        if (element is not Locatable locatable)
        {
            TemplateNode[] conforming = [.. nodes.Where(node => Conforms(info, node.Effective.RmTypeName))];
            return conforming.Length == 1 ? new ConstraintFrame(element, path, conforming[0]) : Open(element, path, refuse);
        }

        TemplateNode? same = null;
        foreach (TemplateNode node in nodes)
        {
            if (node.Effective is not ArchetypeSlot && (node.NodeId == locatable.ArchetypeNodeId || node.UseSite.NodeId == locatable.ArchetypeNodeId) && Conforms(info, node.Effective.RmTypeName))
            {
                // Same-id children no route told apart by name: which constraint, if any, admits it is unknown.
                same = same is null ? node : throw refuse.Off(path);
            }
        }

        if (same is not null)
        {
            Archetyped? derived = same.UseSite is CArchetypeRoot root ? SdtLocatableIdentity.Details(root) : null;
            if (locatable.ArchetypeDetails is { } details && !SdtLocatableIdentity.KeepsIdentity(source, details, derived, isRoot: false))
            {
                throw refuse.Mismatch(path.Then(ArchetypeDetails));
            }

            return new ConstraintFrame(element, path, same);
        }

        bool unsupported = false;
        foreach (TemplateNode node in nodes)
        {
            if (node.Effective is ArchetypeSlot slot && Conforms(info, slot.RmTypeName))
            {
                ConstraintFrame filler = Open(element, path, refuse);
                switch (ledger.CheckPattern((budget, token) => ConstraintValue.CheckSlot(
                    slot, locatable.ArchetypeNodeId ?? string.Empty, units => ledger.ChargeWork(units, refuse.Ordinal),
                    patternBudget: budget, cancellationToken: token)))
                {
                    case null:
                        return filler;
                    case { Code: UnsupportedConstraint }:
                        unsupported = true;
                        break;
                }
            }
        }

        throw unsupported ? refuse.Unsupported(path) : refuse.Off(path);
    }

    /// <summary>
    /// Admits an object where the template constrains no archetype (an open attribute, a slot filler): an archetype root
    /// there may name only its own node id as archetype id and claim no template.
    /// </summary>
    private static ConstraintFrame Open(object element, SdtRmPathNode path, Refusal refuse)
    {
        if (element is Locatable { ArchetypeDetails: { } details } locatable
            && (details.ArchetypeId?.Value != locatable.ArchetypeNodeId || details.TemplateId is not null))
        {
            throw refuse.Mismatch(path.Then(ArchetypeDetails));
        }

        return new ConstraintFrame(element, path, Constraint: null);
    }

    /// <summary>The child constraints of <paramref name="constraints"/> on <paramref name="owner"/>, internal references resolved.</summary>
    private List<TemplateNode> Children(TemplateNode owner, IReadOnlyList<CAttribute> constraints, SdtRmPathNode path, Refusal refuse)
    {
        var nodes = new List<TemplateNode>();
        foreach (CAttribute constraint in constraints)
        {
            ledger.ChargeWork(1 + constraint.Children.Count, refuse.Ordinal);
            if (constraint.Existence.Upper is { } upper && (constraint.Existence.UpperIncluded ? upper : upper - 1) <= 0)
            {
                throw refuse.Off(path);
            }

            TemplateDescent descent = TemplateConstraintResolver.Children(owner, constraint, units => ledger.ChargeWork(units, refuse.Ordinal));
            if (descent.Issue is not null)
            {
                throw refuse.Unsupported(path);
            }

            nodes.AddRange(descent.Nodes);
        }

        return nodes;
    }

    private static bool Conforms(RmTypeInfo info, string rmType) =>
        RmTypeRegistry.TryGet(rmType, out RmTypeInfo? declared) ? info.Conforms(declared.RmGenericName) : info.Conforms(rmType);

    /// <summary>An object to check at <paramref name="Path"/>.</summary>
    private abstract record Frame(object Value, SdtRmPathNode Path);

    /// <summary>An object a route reaches: the routes its children take from it and the step that reached it.</summary>
    private sealed record RouteFrame(object Value, SdtRmPathNode Path, List<(WebTemplateNode Node, int Step)> Routes, WebTemplateRouteStep Step) : Frame(Value, Path);

    /// <summary>An object no route reaches, admitted by <paramref name="Constraint"/>, or by none where nothing constrains it.</summary>
    private sealed record ConstraintFrame(object Value, SdtRmPathNode Path, TemplateNode? Constraint) : Frame(Value, Path);

    /// <summary>The refusals of one check: off the template and a foreign null flavour depend on the direction.</summary>
    private readonly record struct Refusal(bool Reading, int? Ordinal)
    {
        public SdtRefusalException Off(SdtRmPathNode at) => Reading
            ? Refuse(SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage, at)
            : Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, at);

        public SdtRefusalException Flavour(SdtRmPathNode at) => Reading
            ? Refuse(SdtIssueCodes.InvalidValue, SdtIssueCodes.InvalidValueMessage, at)
            : Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, at);

        public SdtRefusalException Mismatch(SdtRmPathNode at) => Refuse(SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage, at);

        public SdtRefusalException Unsupported(SdtRmPathNode at) => Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, at);

        private SdtRefusalException Refuse(string code, string message, SdtRmPathNode at) => SdtRefusals.Refuse(code, message, Ordinal, at.ToString());
    }
}