// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The call-local lookup the binder reads the web template through: the accepted root spellings, each retained node's
/// final children by exact id, and the same-base sibling groups behind the second-sibling alias. Lookups are built
/// lazily, once per parent node, and charged when built; nothing is cached across calls.
/// </summary>
internal sealed class SdtTemplateIndex
{
    private const string ContextAttribute = "context";
    private const string HistoryType = "HISTORY";
    private const string DataAttribute = "data";

    private readonly SdtContext _context;
    private readonly SdtRootAdmission _roots;
    private readonly Dictionary<WebTemplateNode, Dictionary<string, int>> _positions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<WebTemplateNode, Dictionary<WebTemplateNode, int>> _nodePositions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<WebTemplateNode, Dictionary<string, WebTemplateNode>> _attributeChildren = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<WebTemplateNode, (WebTemplateRouteStep? Step, bool IsAmbiguous)> _histories = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<WebTemplateNode, Dictionary<string, List<WebTemplateNode>>> _sameBase = new(ReferenceEqualityComparer.Instance);

    private SdtTemplateIndex(SdtContext context, SdtRootAdmission roots)
    {
        _context = context;
        _roots = roots;
    }

    /// <summary>Gets the web template's root id, the spelling this library writes.</summary>
    public string TemplateRoot => _roots.TemplateRoot;

    /// <summary>
    /// Gets the id of the root archetype's term in the template's default language (the EHRbase root spelling), or
    /// <see langword="null"/> when the term is missing or generates the template id itself.
    /// </summary>
    public string? ArchetypeRoot => _roots.ArchetypeRoot;

    /// <summary>
    /// Returns the index of <paramref name="context"/>'s template, whose root spellings <see cref="SdtRootAdmission"/>
    /// admits (<c>unsupported-template</c> otherwise), the same rule the writer applies.
    /// </summary>
    public static SdtTemplateIndex Create(SdtContext context) =>
        new(context, SdtRootAdmission.Admit(context.Template, context.Ledger));

    /// <summary>Returns the final child of <paramref name="parent"/> whose id is exactly <paramref name="id"/>, or <see langword="null"/>.</summary>
    public WebTemplateNode? Child(WebTemplateNode parent, string id, int ordinal)
    {
        _context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(id.Length), ordinal);
        return Positions(parent, ordinal).TryGetValue(id, out int position) ? parent.Children[position] : null;
    }

    /// <summary>
    /// Returns the position of <paramref name="child"/> among <paramref name="parent"/>'s children, the order children
    /// stage in. Children are placed by reference, never by hashing the child's id, which an <c>_</c> spelling may reach
    /// however long the template generated it: the lookup is built with the id lookup when the parent has one, else on
    /// its own for one unit per child, once per parent.
    /// </summary>
    public int PositionOf(WebTemplateNode parent, WebTemplateNode child, int ordinal)
    {
        if (!_nodePositions.TryGetValue(parent, out Dictionary<WebTemplateNode, int>? positions))
        {
            _context.Ledger.ChargeWork(parent.Children.Count, ordinal);
            positions = NodePositions(parent);
        }

        return positions[child];
    }

    /// <summary>
    /// Returns the child the template generates for RM attribute <paramref name="attribute"/> of <paramref name="parent"/>
    /// itself (a one-step route), so an <c>_</c> spelling of that attribute addresses the template's node. The first such
    /// child per attribute wins; the lookup is built once per parent.
    /// </summary>
    public WebTemplateNode? AttributeChild(WebTemplateNode parent, string attribute, int ordinal)
    {
        _context.Ledger.ChargeWork(1, ordinal);
        if (!_attributeChildren.TryGetValue(parent, out Dictionary<string, WebTemplateNode>? children))
        {
            _context.Ledger.ChargeWork(parent.Children.Count, ordinal);
            children = new Dictionary<string, WebTemplateNode>(StringComparer.Ordinal);
            foreach (WebTemplateNode child in parent.Children)
            {
                if (child.Route is [{ } step])
                {
                    children.TryAdd(step.Attribute, child);
                }
            }

            _attributeChildren.Add(parent, children);
        }

        return children.GetValueOrDefault(attribute);
    }

    /// <summary>Returns the composition's <c>context</c> node, the target of the root context aliases, or <see langword="null"/>.</summary>
    public WebTemplateNode? ContextNode(int ordinal) => AttributeChild(_context.Template.Tree, ContextAttribute, ordinal);

    /// <summary>
    /// Resolves the EHRbase spelling of a second same-named sibling (<c>minimal2</c> for the generated <c>minimal_1</c>):
    /// <paramref name="name"/> is a base id followed by <c>2</c>, exactly two children are generated from names whose id
    /// is that base, the first of them keeps the base id and the other carries a <c>_N</c> suffix. More such siblings make
    /// the spelling ambiguous. The caller has already found no child literally named <paramref name="name"/>.
    /// </summary>
    public SdtSiblingAlias SecondSibling(WebTemplateNode parent, string name, int ordinal)
    {
        if (name is not [_, .., '2'])
        {
            return SdtSiblingAlias.None;
        }

        string baseId = name[..^1];
        _context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(baseId.Length), ordinal);
        if (!SameBase(parent, ordinal).TryGetValue(baseId, out List<WebTemplateNode>? siblings) || siblings.Count < 2)
        {
            return SdtSiblingAlias.None;
        }

        return siblings is [{ } first, { } second] && first.Id == baseId && second.Id != baseId
            ? new SdtSiblingAlias(second, IsAmbiguous: false)
            : new SdtSiblingAlias(null, IsAmbiguous: true);
    }

    /// <summary>
    /// Returns the route step to the one history of <paramref name="observation"/>, taken from its children's routes when
    /// any pass through it, else from the template; <see langword="null"/> when it has none, and a refusal when it has
    /// several. Resolved once per observation.
    /// </summary>
    public WebTemplateRouteStep? History(WebTemplateNode observation, int ordinal, Func<SdtRefusalException> ambiguous)
    {
        _context.Ledger.ChargeWork(1, ordinal);
        if (!_histories.TryGetValue(observation, out (WebTemplateRouteStep? Step, bool IsAmbiguous) history))
        {
            history = FindHistory(observation, ordinal);
            _histories.Add(observation, history);
        }

        return history.IsAmbiguous ? throw ambiguous() : history.Step;
    }

    private (WebTemplateRouteStep? Step, bool IsAmbiguous) FindHistory(WebTemplateNode observation, int ordinal)
    {
        _context.Ledger.ChargeWork(observation.Children.Count, ordinal);
        WebTemplateRouteStep? found = null;
        foreach (WebTemplateNode child in observation.Children)
        {
            if (child.Route is [{ Attribute: DataAttribute, RmType: HistoryType } step, ..])
            {
                if (found is not null && !ReferenceEquals(found.UseSite, step.UseSite))
                {
                    return (null, true);
                }

                found = step;
            }
        }

        if (found is not null || observation.Route is not [.., { Effective: { } effective } owner])
        {
            return (found, false);
        }

        CObject[] histories = [.. effective.Children.Where(attribute => attribute.RmAttributeName == DataAttribute)
            .SelectMany(attribute => attribute.Children).Where(child => child.RmTypeName == HistoryType)];
        _context.Ledger.ChargeWork(histories.Length, ordinal);
        return histories switch
        {
            [] => (null, false),
            [var history] => (new WebTemplateRouteStep(DataAttribute, effective.Children.First(attribute => attribute.Children.Contains(history)), history, history, owner.OwningRoot, history.NodeId), false),
            _ => (null, true),
        };
    }

    private Dictionary<string, int> Positions(WebTemplateNode parent, int ordinal)
    {
        if (!_positions.TryGetValue(parent, out Dictionary<string, int>? positions))
        {
            _context.Ledger.ChargeWork(parent.Children.Count + parent.Children.Sum(child => SdtLedger.ScanUnits(child.Id.Length)), ordinal);
            positions = new Dictionary<string, int>(parent.Children.Count, StringComparer.Ordinal);
            for (int position = 0; position < parent.Children.Count; position++)
            {
                positions.Add(parent.Children[position].Id, position);
            }

            _positions.Add(parent, positions);

            // Paid with the id lookup above: one more pass over the same children.
            if (!_nodePositions.ContainsKey(parent))
            {
                NodePositions(parent);
            }
        }

        return positions;
    }

    private Dictionary<WebTemplateNode, int> NodePositions(WebTemplateNode parent)
    {
        var positions = new Dictionary<WebTemplateNode, int>(parent.Children.Count, ReferenceEqualityComparer.Instance);
        for (int position = 0; position < parent.Children.Count; position++)
        {
            positions.Add(parent.Children[position], position);
        }

        _nodePositions.Add(parent, positions);
        return positions;
    }

    /// <summary>Groups <paramref name="parent"/>'s children by the base id their names generate, keeping only children whose id is that base or base <c>_N</c>.</summary>
    private Dictionary<string, List<WebTemplateNode>> SameBase(WebTemplateNode parent, int ordinal)
    {
        if (!_sameBase.TryGetValue(parent, out Dictionary<string, List<WebTemplateNode>>? groups))
        {
            groups = new Dictionary<string, List<WebTemplateNode>>(StringComparer.Ordinal);
            foreach (WebTemplateNode child in parent.Children)
            {
                if (child.Name is not { } childName)
                {
                    continue;
                }

                _context.Ledger.ChargeText(childName.Length, ordinal);
                string baseId = WebTemplateIds.FromName(childName);

                // The alias is the base id and '2', a key part of at most SdtIdentifiers.MaxLength: a longer base can never
                // be looked up, so it is neither compared nor hashed.
                if (baseId.Length < SdtIdentifiers.MaxLength && IsGeneratedFrom(child.Id, baseId))
                {
                    (groups.TryGetValue(baseId, out List<WebTemplateNode>? group) ? group : groups[baseId] = []).Add(child);
                }
            }

            _sameBase.Add(parent, groups);
        }

        return groups;
    }

    private static bool IsGeneratedFrom(string id, string baseId) =>
        id == baseId
        || (id.Length > baseId.Length + 1 && id.StartsWith(baseId, StringComparison.Ordinal) && id[baseId.Length] == '_'
            && !id.AsSpan(baseId.Length + 1).ContainsAnyExceptInRange('0', '9'));
}
