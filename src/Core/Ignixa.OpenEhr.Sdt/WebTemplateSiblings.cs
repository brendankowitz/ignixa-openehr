// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Turns the final children of a retained node into nodes: sibling-unique ids (design C.2 step 7), <c>dependsOn</c>
/// (C.9) and the container cardinalities the node carries (C.10). Runs once the children are final, after level removal.
/// </summary>
internal static class WebTemplateSiblings
{
    private const string Data = "data";

    /// <summary>Returns the children of a <paramref name="parentRmType"/> node at <paramref name="path"/> and the cardinalities it carries.</summary>
    public static (IReadOnlyList<WebTemplateNode> Nodes, IReadOnlyList<WebTemplateCardinality> Cardinalities) Finalize(
        string parentRmType, WebTemplateDrafts drafts, WebTemplateGenerationContext context, string path)
    {
        var children = drafts.Nodes;
        context.ChargeWork(children.Count, path);
        var ids = WebTemplateIds.MakeUnique([.. children.Select(child => child.IdSource)], context, path);
        foreach (var id in ids)
        {
            context.ChargeText(id, path);
        }

        var dependsOn = DependsOn(parentRmType, children, ids, context, path);
        WebTemplateNode[] nodes = [.. children.Select((child, index) => child.ToNode(ids[index], dependsOn[index]))];
        return (nodes, Cardinalities(drafts.Cardinalities, children, ids, context, path));
    }

    /// <summary>
    /// An observation's protocol children depend on its data children, and an event's state children on its data
    /// children; the children of a collapsed event, spliced into the observation, are linked the same way among themselves.
    /// </summary>
    private static IReadOnlyList<string>[] DependsOn(
        string parentRmType, List<WebTemplateDraft> children, string[] ids, WebTemplateGenerationContext context, string path)
    {
        var dependsOn = Enumerable.Repeat(WebTemplateCollections.EmptyList<string>() as IReadOnlyList<string>, children.Count).ToArray();
        var all = Enumerable.Range(0, children.Count).ToList();
        if (WebTemplateRmTypes.Conforms(parentRmType, "OBSERVATION"))
        {
            Link(all, index => children[index].Route[0].Attribute, "protocol", ids, dependsOn, context, path);
        }
        else if (WebTemplateRmTypes.Conforms(parentRmType, "EVENT"))
        {
            Link(all, index => children[index].Route[0].Attribute, "state", ids, dependsOn, context, path);
        }

        var collapsedEvents = all
            .Select(index => (Index: index, Event: CollapsedEvent(children[index].Route)))
            .Where(child => child.Event >= 0)
            .GroupBy(child => children[child.Index].Route[child.Event], ReferenceEqualityComparer.Instance);
        foreach (var collapsedEvent in collapsedEvents)
        {
            var members = collapsedEvent.Select(child => child.Index).ToList();
            var position = collapsedEvent.First().Event + 1;
            Link(members, index => children[index].Route[position].Attribute, "state", ids, dependsOn, context, path);
        }

        return dependsOn;
    }

    /// <summary>Makes every member reached through <paramref name="dependent"/> depend on the members reached through <c>data</c>.</summary>
    private static void Link(
        List<int> members,
        Func<int, string> attribute,
        string dependent,
        string[] ids,
        IReadOnlyList<string>[] dependsOn,
        WebTemplateGenerationContext context,
        string path)
    {
        string[] targets = [.. members.Where(index => attribute(index) == Data).Select(index => ids[index])];
        if (targets.Length == 0)
        {
            return;
        }

        foreach (var index in members.Where(index => attribute(index) == dependent))
        {
            foreach (var target in targets)
            {
                context.ChargeText(target, path);
            }

            dependsOn[index] = targets;
        }
    }

    /// <summary>Returns the index of the collapsed event a route passes through (an event step that is not the last), or -1.</summary>
    private static int CollapsedEvent(IReadOnlyList<WebTemplateRouteStep> route)
    {
        for (var index = 0; index < route.Count - 1; index++)
        {
            if (route[index].RmType is { } rmType && WebTemplateRmTypes.Conforms(rmType, "EVENT"))
            {
                return index;
            }
        }

        return -1;
    }

    private static IReadOnlyList<WebTemplateCardinality> Cardinalities(
        List<WebTemplatePendingCardinality> pending, List<WebTemplateDraft> children, string[] ids, WebTemplateGenerationContext context, string path)
    {
        if (pending.Count == 0)
        {
            return [];
        }

        var idsBySerial = children.Select((child, index) => (child.Serial, Id: ids[index])).ToDictionary(child => child.Serial, child => child.Id);
        var cardinalities = new List<WebTemplateCardinality>(pending.Count);
        foreach (var cardinality in pending)
        {
            // A pending cardinality travels up with the drafts it counts, so every member is among the children. Slots
            // produce no draft: a cardinality over slots only has no members and is left out.
            string[] members = [.. cardinality.Members.Select(serial => idsBySerial[serial])];
            if (members.Length > 0)
            {
                Array.ForEach(members, member => context.ChargeText(member, path));
                cardinalities.Add(new WebTemplateCardinality(cardinality.Min, cardinality.Max, members));
            }
        }

        return cardinalities;
    }
}
