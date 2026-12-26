// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Walks the template definition depth first, attributes and alternatives in template order, and applies level removal
/// (design C.3, Simplified Formats 4.6): history and item structures always collapse, an event collapses when it is its
/// history's only event and occurs at most once, and the children of a collapsed level are spliced into its parent in
/// its place. Recursion through internal references is bounded by the depth and work limits, and each reference resolution by
/// the resolver's own hop limit.
/// </summary>
internal sealed class WebTemplateWalker
{
    private const string IsmTransition = "ism_transition";

    private readonly WebTemplateGenerationContext _context;
    private readonly WebTemplateReferences _references;
    private readonly WebTemplateNames _names;
    private readonly WebTemplateNodeFactory _factory;
    private readonly WebTemplateElements _elements;
    private readonly WebTemplateIsmTransition _ismTransition;

    public WebTemplateWalker(WebTemplateGenerationContext context, WebTemplateDefaultPresets defaults)
    {
        _context = context;
        _references = new WebTemplateReferences(context);
        _names = new WebTemplateNames(context, _references);
        _factory = new WebTemplateNodeFactory(context, _references, defaults);
        _elements = new WebTemplateElements(context, _references, _factory);
        _ismTransition = new WebTemplateIsmTransition(context, _references, _factory);
    }

    /// <summary>Returns the root node: the template definition, at the empty path.</summary>
    public WebTemplateNode Root()
    {
        var path = WebTemplatePath.Root;
        const int depth = 1;
        var root = TemplateNode.Root(_context.Template);
        _factory.Enter(depth, path.Text);
        WebTemplateReferences.Prepare(root, _context, path.Text);
        var identity = _names.Root(root);
        var rmType = root.Effective.RmTypeName;
        var children = WebTemplateSiblings.Finalize(rmType, Children(root, path, depth), _context, path.Text);
        var draft = _factory.Draft(identity, identity.Names[0], rmType, rmType, path.Text, root.Occurrences, WebTemplateNodeKind.Archetyped, []) with
        {
            Children = children.Nodes,
            Cardinalities = children.Cardinalities,
        };
        return draft.ToNode(_context.ChargeText(draft.IdSource, path.Text), []);
    }

    /// <summary>
    /// Returns the children of a pathable node: its attributes' objects in template order (its name and an action's
    /// <c>ism_transition</c> handled apart), then synthetic nodes for the RM attributes the template leaves out.
    /// </summary>
    private WebTemplateDrafts Children(TemplateNode node, WebTemplatePath path, int depth)
    {
        var rmType = node.Effective.RmTypeName;
        var isAction = WebTemplateRmTypes.Conforms(rmType, "ACTION");
        var drafts = new WebTemplateDrafts();
        var hasIsmTransition = false;
        foreach (var attribute in node.Effective.Children)
        {
            if (attribute.RmAttributeName == "name")
            {
                continue;
            }

            if (isAction && attribute.RmAttributeName == IsmTransition)
            {
                if (!hasIsmTransition)
                {
                    drafts.Nodes.Add(_ismTransition.Build(node, path, depth + 1));
                    hasIsmTransition = true;
                }

                continue;
            }

            drafts.Add(Attribute(node, rmType, attribute, path, depth + 1));
        }

        drafts.Nodes.AddRange(_factory.SyntheticAttributes(rmType, node.Effective, node.Archetype, path, depth + 1));
        if (isAction && !hasIsmTransition)
        {
            drafts.Nodes.Add(_ismTransition.Build(node, path, depth + 1));
        }

        return drafts;
    }

    /// <summary>
    /// Returns the drafts of one attribute's objects. Slots produce none. When several named nodes in the attribute share a
    /// node id or archetype id, each gets its name in its path predicate. A non-trivial container cardinality is passed up
    /// to the retained ancestor with the drafts it counts.
    /// </summary>
    private WebTemplateDrafts Attribute(TemplateNode parent, string parentRmType, CAttribute attribute, WebTemplatePath parentPath, int depth)
    {
        var name = attribute.RmAttributeName;
        var objects = _references.Children(parent, attribute, WebTemplatePaths.Location(parentPath.Text, name));
        var events = objects.Count(node => WebTemplateRmTypes.Conforms(node.Effective.RmTypeName, "EVENT"));
        var walks = new List<(TemplateNode Node, bool Collapses, WebTemplateIdentity Identity)>(objects.Count);
        foreach (var node in objects.Where(node => node.Effective is not ArchetypeSlot))
        {
            var collapses = Collapses(node, events);
            walks.Add((node, collapses, _names.Identify(node, parentPath.Text, name, collapses)));
        }

        var shared = SharedPredicates(walks.Where(walk => !walk.Collapses).Select(walk => walk.Identity));
        var inContext = WebTemplateSyntheticAttributes.IsInContext(parentRmType, name);
        var drafts = new WebTemplateDrafts();
        foreach (var (node, collapses, identity) in walks)
        {
            var named = identity.Predicate is { } predicate && shared.Contains(predicate);
            drafts.Add(Named(node, attribute, identity, named, parentPath, depth, collapses, inContext));
        }

        if (attribute.Cardinality?.Interval is { } interval && WebTemplateBounds.Of(interval) is var cardinality && IsNonTrivial(cardinality, MemberMaxima(objects, walks)))
        {
            drafts.Cardinalities.Add(new WebTemplatePendingCardinality(cardinality.Min, cardinality.WrittenMax, [.. drafts.Nodes.Select(draft => draft.Serial)]));
        }

        return drafts;
    }

    /// <summary>
    /// Returns the upper occurrence bound (<see langword="null"/> when unbounded) of each member the attribute's objects
    /// generate: one per name an object is generated under, as each name is a node of its own, and one per slot.
    /// </summary>
    private static IEnumerable<int?> MemberMaxima(IReadOnlyList<TemplateNode> objects, List<(TemplateNode Node, bool Collapses, WebTemplateIdentity Identity)> walks) =>
        objects.Where(node => node.Effective is ArchetypeSlot).Select(slot => WebTemplateBounds.Of(slot.Occurrences).Max)
            .Concat(walks.SelectMany(walk => Enumerable.Repeat(WebTemplateBounds.Of(walk.Node.Occurrences).Max, walk.Identity.Names.Count)));

    /// <summary>
    /// Returns the drafts of one object: one per name it is generated under, each with its name in the path predicate
    /// when <paramref name="named"/> (its predicate is shared with a sibling).
    /// </summary>
    private WebTemplateDrafts Named(
        TemplateNode node, CAttribute attribute, WebTemplateIdentity identity, bool named, WebTemplatePath parentPath, int depth, bool collapses, bool inContext)
    {
        var drafts = new WebTemplateDrafts();
        foreach (var name in identity.Names)
        {
            var path = WebTemplatePaths.Child(parentPath, attribute.RmAttributeName, identity.Predicate, named ? name?.Text : null, _context);
            drafts.Add(Node(node, attribute, identity, name, path, depth, collapses, inContext));
        }

        return drafts;
    }

    private static bool Collapses(TemplateNode node, int eventsInAttribute)
    {
        var rmType = node.Effective.RmTypeName;
        return WebTemplateRmTypes.Conforms(rmType, "HISTORY")
            || WebTemplateRmTypes.Conforms(rmType, "ITEM_STRUCTURE")
            || (WebTemplateRmTypes.Conforms(rmType, "EVENT") && WebTemplateBounds.Of(node.Occurrences).Max == 1 && eventsInAttribute == 1);
    }

    /// <summary>Returns the predicates that two or more generated nodes of one attribute share.</summary>
    private static HashSet<string> SharedPredicates(IEnumerable<WebTemplateIdentity> identities) =>
        [.. identities
            .Where(identity => identity.Predicate is not null)
            .SelectMany(identity => identity.Names.Select(_ => identity.Predicate!))
            .GroupBy(predicate => predicate, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any())
            .Select(group => group.Key)];

    /// <summary>
    /// A container cardinality matters when the members' own occurrences do not already imply its upper bound, which is
    /// below the sum of the generated members' upper occurrence bounds (unbounded when any member is; an object generated
    /// under several names is that many members), or when it requires more than one member. Slots count as members: what
    /// fills them occupies the attribute too. A lower bound of 1 is not carried even over optional members, as EHRbase
    /// does not carry it; it stays on the members' routes (<see cref="WebTemplateRouteStep.Constraint"/>) with the rest of
    /// the attribute constraint.
    /// </summary>
    private static bool IsNonTrivial(WebTemplateBounds cardinality, IEnumerable<int?> memberMaxima)
    {
        if (cardinality.Min > 1)
        {
            return true;
        }

        if (cardinality.Max is not { } upper)
        {
            return false;
        }

        long allowed = 0;
        foreach (var max in memberMaxima)
        {
            if (max is null)
            {
                return true;
            }

            allowed += max.Value;
        }

        return upper < allowed;
    }

    /// <summary>Returns the drafts one object contributes under one of its names: itself, or its children when it collapses.</summary>
    private WebTemplateDrafts Node(
        TemplateNode node, CAttribute attribute, WebTemplateIdentity identity, WebTemplateName? name, WebTemplatePath path, int depth, bool collapses, bool inContext)
    {
        _factory.Enter(depth, path.Text);
        var step = new WebTemplateRouteStep(attribute.RmAttributeName, attribute, node.UseSite, node.Effective, node.Archetype, identity.Predicate);
        var rmType = node.Effective.RmTypeName;
        if (WebTemplateRmTypes.Conforms(rmType, "ELEMENT"))
        {
            return WebTemplateDrafts.Of(_elements.Build(node, identity, name, step, path, depth, inContext));
        }

        if (!WebTemplateRmTypes.IsPathable(rmType))
        {
            var content = _factory.Value(rmType, node, node.Archetype, path, depth);
            return WebTemplateDrafts.Of(_factory.Draft(identity, name, attribute.RmAttributeName, rmType, path.Text, node.Occurrences, WebTemplateNodeKind.Archetyped, [step]) with
            {
                Inputs = content.Inputs,
                ProportionTypes = content.ProportionTypes,
                Children = content.Children,
                InContext = inContext,
            });
        }

        var children = Children(node, path, depth);
        if (collapses)
        {
            return Spliced(children, step);
        }

        var final = WebTemplateSiblings.Finalize(rmType, children, _context, path.Text);
        return WebTemplateDrafts.Of(_factory.Draft(identity, name, attribute.RmAttributeName, rmType, path.Text, node.Occurrences, WebTemplateNodeKind.Archetyped, [step]) with
        {
            Children = final.Nodes,
            Cardinalities = final.Cardinalities,
            InContext = inContext,
        });
    }

    /// <summary>Returns the children of a collapsed level, each reached through the level's step, with the cardinalities they carry up.</summary>
    private static WebTemplateDrafts Spliced(WebTemplateDrafts children, WebTemplateRouteStep collapsed)
    {
        var spliced = new WebTemplateDrafts();
        spliced.Nodes.AddRange(children.Nodes.Select(child => child.Through(collapsed)));
        spliced.Cardinalities.AddRange(children.Cardinalities);
        return spliced;
    }
}
