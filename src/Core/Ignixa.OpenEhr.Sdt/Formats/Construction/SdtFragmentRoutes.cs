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
/// A LOCATABLE no route reaches is admitted only where the operational template itself admits it, an attribute it
/// leaves open or a child constraint of its node id (the web template retains only what fields can address); what
/// lies below such an object is template validation's. Unlike the emitter it does not require what only fields need
/// (list order, derived names of collapsed levels, every member accounted): that is what the fragment carries. Values
/// and other non-locatable members are the fragment's own. Iterative, each element and attribute charged as work.
/// </summary>
internal sealed class SdtFragmentRoutes(SdtRouteMatch match, OperationalTemplate source, SdtLedger ledger)
{
    private const string ArchetypeDetails = SdtRmAttributes.ArchetypeDetails;

    /// <summary>
    /// Checks <paramref name="fragment"/>, an occurrence of <paramref name="node"/> reached by <paramref name="step"/> at
    /// <paramref name="path"/>, each refusal at the RM path of the offending member. An identity change is refused
    /// <c>template-mismatch</c>. A LOCATABLE off the routes is refused <c>template-mismatch</c> when
    /// <paramref name="reading"/>, else <c>unrepresentable</c>. An ELEMENT null flavour outside the openEHR null flavours
    /// (<see cref="SdtNullFlavours"/>), which its <c>_null_flavour</c> field would refuse, is refused <c>invalid-value</c>
    /// when reading, else <c>unrepresentable</c>: a fragment is no way around a field's check.
    /// </summary>
    public void Check(object fragment, WebTemplateNode node, WebTemplateRouteStep step, SdtRmPathNode path, bool reading, int? ordinal)
    {
        (string offRouteCode, string offRouteMessage) = reading
            ? (SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage)
            : (SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage);
        (string flavourCode, string flavourMessage) = reading
            ? (SdtIssueCodes.InvalidValue, SdtIssueCodes.InvalidValueMessage)
            : (SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage);
        var pending = new Stack<Frame>();
        pending.Push(new Frame(fragment, Routes(node), step, path));
        var children = new List<Frame>();
        while (pending.TryPop(out Frame? frame))
        {
            ledger.ChargeWork(1);
            if (frame.Value is Element { NullFlavour: { } flavour } && !SdtNullFlavours.IsFlavour(flavour))
            {
                throw SdtRefusals.Refuse(flavourCode, flavourMessage, ordinal, frame.Path.Then(SdtRmAttributes.NullFlavour).ToString());
            }

            if (frame.Value is Locatable locatable)
            {
                if (locatable.ArchetypeNodeId != SdtLocatableIdentity.NodeId(source, frame.Step))
                {
                    throw Mismatch(frame.Path, ordinal);
                }

                if (locatable.ArchetypeDetails is { } details && !SdtLocatableIdentity.KeepsIdentity(source, details, SdtLocatableIdentity.Details(source, frame.Step), isRoot: false))
                {
                    throw Mismatch(frame.Path.Then(ArchetypeDetails), ordinal);
                }
            }

            if (!RmTypeRegistry.TryGetByClrType(frame.Value.GetType(), out RmTypeInfo? info))
            {
                continue;
            }

            children.Clear();
            var routed = new HashSet<string>(StringComparer.Ordinal);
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
                    else if (element is null || (element is Locatable unmatched && !Permits(frame.Step, group.Key, unmatched)))
                    {
                        throw Off(elementPath);
                    }
                }
            }

            ledger.ChargeWork(info.Attributes.Count);
            foreach (RmAttributeInfo attribute in info.Attributes)
            {
                if (!routed.Contains(attribute.Name) && Forbidden(frame.Value, frame.Step, attribute) is { } at)
                {
                    throw Off(frame.Path.Then(attribute.Name, attribute.IsContainer ? at : null));
                }
            }

            for (int index = children.Count - 1; index >= 0; index--)
            {
                pending.Push(children[index]);
            }
        }

        SdtRefusalException Off(SdtRmPathNode at) => SdtRefusals.Refuse(offRouteCode, offRouteMessage, ordinal, at.ToString());
    }

    /// <summary>
    /// Matches an element as the emitter does: an occurrence of the one child node it is, continued as
    /// <paramref name="next"/> when that node is a structure or an element (a value node ends the walk), or a collapsed
    /// level all fitting routes pass through. False when it is neither (the caller tolerates a non-locatable value).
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
                next = new Frame(element, Routes(node), node.Route[SdtRmPath.ObjectStep(node)], path);
            }

            return true;
        }

        if (occurrences.Length == 0 && fitting.Length > 0 && info is not null)
        {
            WebTemplateRouteStep step = fitting[0].Node.Route[fitting[0].Step];
            if (fitting.All(route => SdtRouteMatch.SameStep(route.Node.Route[route.Step], step)))
            {
                next = new Frame(element, [.. fitting.Select(route => (route.Node, route.Step + 1))], step, path);
                return true;
            }
        }

        return false;
    }

    /// <summary>The routes of <paramref name="node"/>'s children, each from its first step; none below an element.</summary>
    private static List<(WebTemplateNode Node, int Step)> Routes(WebTemplateNode node) =>
        node.Kind == WebTemplateNodeKind.ElementValue ? [] : [.. node.Children.Select(child => (child, 0))];

    /// <summary>
    /// The list position (0 for a single value) of the first LOCATABLE in an attribute no route passes that the template
    /// does not permit there (see <see cref="Permits"/>), or <see langword="null"/>.
    /// </summary>
    private int? Forbidden(object value, WebTemplateRouteStep step, RmAttributeInfo attribute)
    {
        switch (attribute.Get(value))
        {
            case Locatable locatable:
                return Permits(step, attribute.Name, locatable) ? null : 0;
            case IList list:
                ledger.ChargeWork(list.Count);
                for (int index = 0; index < list.Count; index++)
                {
                    if (list[index] is Locatable item && !Permits(step, attribute.Name, item))
                    {
                        return index;
                    }
                }

                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// True when the operational template admits <paramref name="locatable"/> in <paramref name="attribute"/> of the
    /// object <paramref name="step"/> reaches although the web template gives it no route (the generator retains only
    /// what fields can address): the owner's effective constraint leaves the attribute open (declares nothing for it),
    /// or one of its child constraints admits it (an archetype slot, or the same node or archetype id and a conforming
    /// RM type). A prohibited attribute (existence 0..0) admits none. What lies below an admitted object has no route to
    /// check; template validation covers it.
    /// </summary>
    private bool Permits(WebTemplateRouteStep step, string attribute, Locatable locatable)
    {
        if (step.Effective is not { } owner)
        {
            return true;
        }

        IReadOnlyList<CAttribute> constraints = owner.FindAttributes(attribute);
        if (constraints.Count == 0)
        {
            return true;
        }

        RmTypeRegistry.TryGetByClrType(locatable.GetType(), out RmTypeInfo? info);
        foreach (CAttribute constraint in constraints)
        {
            ledger.ChargeWork(1 + constraint.Children.Count);
            if (constraint.Existence.Upper is { } upper && (constraint.Existence.UpperIncluded ? upper : upper - 1) <= 0)
            {
                return false;
            }

            foreach (CObject child in constraint.Children)
            {
                bool sameNode = child.NodeId == locatable.ArchetypeNodeId || (child is CArchetypeRoot root && root.ArchetypeId == locatable.ArchetypeNodeId);
                if (child is ArchetypeSlot || (sameNode && info is not null && Conforms(info, child.RmTypeName)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool Conforms(RmTypeInfo info, string rmType) =>
        RmTypeRegistry.TryGet(rmType, out RmTypeInfo? declared) ? info.Conforms(declared.RmGenericName) : info.Conforms(rmType);

    private static SdtRefusalException Mismatch(SdtRmPathNode path, int? ordinal) =>
        SdtRefusals.Refuse(SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage, ordinal, path.ToString());

    /// <summary>An object to check at <paramref name="Path"/>: the routes its children take from it and the step that reached it.</summary>
    private sealed record Frame(object Value, List<(WebTemplateNode Node, int Step)> Routes, WebTemplateRouteStep Step, SdtRmPathNode Path);
}
