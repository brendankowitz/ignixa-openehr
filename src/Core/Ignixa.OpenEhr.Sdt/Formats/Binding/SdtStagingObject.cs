// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The mutable, call-local builder of one <see cref="SdtStagedObject"/>, owned by the staging driver. It interns its
/// children by identity (a node and index, or a hidden level's use site), so every field through the same parent,
/// attribute and use site reaches the same object; it refuses a second distinct child in a single-valued RM attribute
/// and a second assignment of a slot as they arrive, and checks index density, fragment overlaps and an element's null
/// flavour against its value when it is frozen, so both orders of a conflict are refused.
/// </summary>
internal sealed class SdtStagingObject
{
    private const string ValueAttribute = "value";

    private static readonly object ValueIdentity = new();

    private readonly Dictionary<ChildKey, SdtStagingObject> _children = new(ChildKeyComparer.Instance);
    private readonly List<SdtStagingObject> _childList = [];
    private readonly Dictionary<string, SdtStagingObject> _singleSlots = new(StringComparer.Ordinal);
    private readonly Dictionary<WebTemplateNode, SdtIndexGroup> _nodeGroups = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, SdtIndexGroup> _attributeGroups = new(StringComparer.Ordinal);
    private readonly HashSet<(string Attribute, int Index)> _attributeIndices = [];
    private readonly Dictionary<string, SdtStagedField> _fields = new(StringComparer.Ordinal);

    private SdtStagingObject(SdtStagingObject? parent, SdtStagedObjectRole role, WebTemplateRouteStep? step, WebTemplateNode? node, int? index, object identity, int orderKey)
    {
        Parent = parent;
        Role = role;
        Step = step;
        Node = node;
        Index = index;
        Identity = identity;
        OrderKey = orderKey;
        Depth = (parent?.Depth ?? 0) + 1;
        Sequence = parent?._childList.Count ?? 0;
    }

    public SdtStagingObject? Parent { get; }

    public SdtStagedObjectRole Role { get; }

    /// <summary>Gets how the parent reaches this object; a merged value's step changes when a field selects its alternative.</summary>
    public WebTemplateRouteStep? Step { get; private set; }

    public WebTemplateNode? Node { get; }

    public int? Index { get; }

    /// <summary>Gets the RM object's depth; the composition is 1.</summary>
    public int Depth { get; }

    /// <summary>Gets the alternative a field selected, for a merged value.</summary>
    public SdtValueBranch Branch { get; private set; }

    /// <summary>Gets the highest property visit that assigned this object or anything below it.</summary>
    public int MaxOrdinal { get; private set; } = -1;

    /// <summary>Gets the RM type of the object: the node's, the step's, else the registered type of the attribute.</summary>
    public string RmType => Role switch
    {
        SdtStagedObjectRole.Root => Node!.RmType,
        SdtStagedObjectRole.Occurrence when Node!.Kind == WebTemplateNodeKind.ElementValue => Step?.RmType ?? "ELEMENT",
        SdtStagedObjectRole.Occurrence => Node!.RmType,
        SdtStagedObjectRole.Value => Step?.RmType ?? Node!.RmType,
        _ => Step!.RmType ?? SdtRmAttributes.AttributeType(Parent!.RmType, Step.Attribute) ?? string.Empty,
    };

    private object Identity { get; }

    private int OrderKey { get; set; }

    private int Sequence { get; }

    /// <summary>Creates the composition's builder.</summary>
    public static SdtStagingObject Root(WebTemplateNode tree) => new(null, SdtStagedObjectRole.Root, null, tree, null, tree, 0);

    /// <summary>Records that the field of <paramref name="ordinal"/> reached this object.</summary>
    public void Touch(int ordinal) => MaxOrdinal = Math.Max(MaxOrdinal, ordinal);

    /// <summary>Returns the hidden level reached through <paramref name="step"/>, shared by every node routed through it.</summary>
    public SdtStagingObject Level(WebTemplateRouteStep step, int orderKey, SdtStagingDriver driver) =>
        Intern(new ChildKey((object?)step.UseSite ?? (object?)step.Constraint ?? step, -1), step, SdtStagedObjectRole.Level, node: null, index: null, orderKey, driver);

    /// <summary>Returns occurrence <paramref name="index"/> of <paramref name="node"/>, reached through <paramref name="step"/>.</summary>
    public SdtStagingObject Occurrence(WebTemplateRouteStep step, WebTemplateNode node, int? index, SdtBoundOccurrence bound, int orderKey, SdtStagingDriver driver)
    {
        var key = new ChildKey(node, index ?? -1);
        bool existed = _children.ContainsKey(key);
        SdtStagingObject occurrence = Intern(key, step, SdtStagedObjectRole.Occurrence, node, index, orderKey, driver);
        if (!existed && index is { } position)
        {
            (_nodeGroups.TryGetValue(node, out SdtIndexGroup? group) ? group : _nodeGroups[node] = new SdtIndexGroup()).Add(position, bound.IndexSpan, bound.Ordinal);
        }

        return occurrence;
    }

    /// <summary>
    /// Returns the value of this element-value occurrence. For a merged coded text, <paramref name="branch"/> selects the
    /// alternative: the first field that decides it fixes it, and a field deciding the other one is a conflict.
    /// </summary>
    public SdtStagingObject Value(SdtValueBranch branch, SdtStagingDriver driver)
    {
        WebTemplateNode node = Node!;
        SdtStagingObject value = Intern(new ChildKey(ValueIdentity, -1), BranchStep(node, branch), SdtStagedObjectRole.Value, node, index: null, orderKey: -1, driver);
        if (branch != SdtValueBranch.Either)
        {
            if (value.Branch == SdtValueBranch.Either)
            {
                (value.Branch, value.Step) = (branch, BranchStep(node, branch));
            }
            else if (value.Branch != branch)
            {
                throw driver.Conflict(value);
            }
        }

        return value;
    }

    /// <summary>Assigns the bound field's slot once; a second assignment of the same slot is refused (<c>duplicate-field</c>).</summary>
    public void Assign(SdtBoundField bound, SdtStagingDriver driver)
    {
        SdtFieldAddress address = bound.Address;
        SdtField field = bound.Field;
        driver.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(address.Key.Length), field.Ordinal);
        driver.CheckDepth(Depth + Levels(address));
        if (_fields.ContainsKey(address.Key))
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.DuplicateField, SdtIssueCodes.DuplicateFieldMessage, field.Ordinal, Path());
        }

        _fields.Add(address.Key, new SdtStagedField(address, field.Value, field.Ordinal));
        if (address is { Attribute: { } attribute, AttributeIndex: { } index } && _attributeIndices.Add((attribute, index)))
        {
            (_attributeGroups.TryGetValue(attribute, out SdtIndexGroup? group) ? group : _attributeGroups[attribute] = new SdtIndexGroup()).Add(index, bound.AttributeIndexSpan, field.Ordinal);
        }
    }

    /// <summary>Returns the diagnostic path of this object: registered attribute names and occurrence indices.</summary>
    public string Path()
    {
        var steps = new Stack<SdtStagingObject>();
        for (SdtStagingObject? current = this; current?.Parent is not null; current = current.Parent)
        {
            steps.Push(current);
        }

        if (steps.Count == 0)
        {
            return SdtIssueCodes.RootPath;
        }

        var builder = new StringBuilder();
        while (steps.TryPop(out SdtStagingObject? step) && builder.Length <= SdtIssue.MaxPathLength)
        {
            SdtRmPath.Append(builder, step.Step?.Attribute ?? ValueAttribute, step.Index);
        }

        return builder.ToString();
    }

    /// <summary>Checks this object's own constraints, then freezes it and everything below it.</summary>
    public SdtStagedObject Freeze(SdtStagingDriver driver)
    {
        driver.Ledger.ChargeWork(1 + _fields.Count + _childList.Count);
        CheckDensity(driver);
        CheckFragments(driver);
        CheckNullFlavour(driver);
        SdtStagedField[] fields = [.. _fields.Values];
        driver.Ledger.ChargeWork((long)fields.Length * Log2(fields.Length));
        Array.Sort(fields, static (left, right) => string.CompareOrdinal(left.Address.Key, right.Address.Key));
        ImmutableArray<SdtStagedObject>.Builder children = ImmutableArray.CreateBuilder<SdtStagedObject>(_childList.Count);
        foreach (SdtStagingObject child in OrderedChildren(driver))
        {
            children.Add(child.Freeze(driver));
        }

        return new SdtStagedObject(Role, Step, Node, Index, RmType, children.MoveToImmutable(), [.. fields]);
    }

    private static WebTemplateRouteStep BranchStep(WebTemplateNode node, SdtValueBranch branch)
    {
        if (node.ValueBranches.Count < 2)
        {
            return node.Route[^1];
        }

        string type = branch == SdtValueBranch.Text ? "DV_TEXT" : "DV_CODED_TEXT";
        return node.ValueBranches.First(candidate => candidate.RmType == type);
    }

    private static int Log2(int count) => count < 2 ? 1 : 32 - int.LeadingZeroCount(count - 1);

    /// <summary>
    /// The RM objects a field reaches below this object, which count against <see cref="SdtFormatOptions.MaxDepth"/> like
    /// staged levels do: its attribute's object, one per sub-path step (a thumbnail, a range, a bound, a mapping), and the
    /// interval a reference range's bound sits in.
    /// </summary>
    private static int Levels(SdtFieldAddress address)
    {
        int levels = address.Attribute is null ? 0 : 1;
        ImmutableArray<SdtFieldStep> tail = address.Tail;
        for (int step = 0; step < tail.Length; step++)
        {
            bool boundInRange = tail[step] is { IsRmAttribute: true, Name: "other_reference_ranges" }
                && step + 1 < tail.Length && tail[step + 1] is { IsRmAttribute: false, Name: "lower" or "upper" };
            levels += boundInRange ? 2 : 1;
        }

        return levels;
    }

    private SdtStagingObject Intern(ChildKey key, WebTemplateRouteStep step, SdtStagedObjectRole role, WebTemplateNode? node, int? index, int orderKey, SdtStagingDriver driver)
    {
        driver.Ledger.ChargeWork(1);
        if (_children.TryGetValue(key, out SdtStagingObject? existing))
        {
            existing.OrderKey = Math.Min(existing.OrderKey, orderKey);
            return existing;
        }

        if (!SdtRmAttributes.IsContainer(RmType, step.Attribute, step.Constraint))
        {
            if (_singleSlots.TryGetValue(step.Attribute, out SdtStagingObject? occupant) && !ReferenceEquals(occupant.Identity, key.Identity))
            {
                throw driver.Conflict(this);
            }
        }

        driver.CheckDepth(Depth + 1);
        driver.Ledger.ChargeNode(driver.Ordinal);
        var child = new SdtStagingObject(this, role, step, node, index, key.Identity, orderKey);
        _children.Add(key, child);
        _childList.Add(child);
        _singleSlots.TryAdd(step.Attribute, child);
        return child;
    }

    /// <summary>Refuses a repeatable node or list attribute whose indices are not exactly 0 to the highest (<c>cardinality</c>).</summary>
    private void CheckDensity(SdtStagingDriver driver)
    {
        foreach ((WebTemplateNode node, SdtIndexGroup group) in _nodeGroups)
        {
            if (!group.IsDense)
            {
                string path = _children[new ChildKey(node, group.Highest)].Path();
                throw SdtRefusals.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, group.HighestOrdinal, path, SdtIssueKind.Index, group.HighestSpan);
            }
        }

        foreach ((string attribute, SdtIndexGroup group) in _attributeGroups)
        {
            if (!group.IsDense)
            {
                var path = new StringBuilder(Parent is null ? string.Empty : Path());
                SdtRmPath.Append(path, attribute, group.Highest);
                throw SdtRefusals.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, group.HighestOrdinal, path.ToString(), SdtIssueKind.Index, group.HighestSpan);
            }
        }

        driver.Ledger.ChargeWork(_nodeGroups.Count + _attributeGroups.Count);
    }

    /// <summary>
    /// Refuses a fragment that overlaps another assignment: a fragment of the whole object beside any other field or
    /// object below, or a fragment of an attribute or sub-path beside anything within it (<c>conflict</c>). Linear in the
    /// fields' prefix lengths: each field looks up its own <c>/</c>-bounded prefixes in the set of fragment prefixes,
    /// instead of every fragment scanning every field.
    /// </summary>
    private void CheckFragments(SdtStagingDriver driver)
    {
        Dictionary<string, SdtStagedField>? fragments = null;
        foreach (SdtStagedField field in _fields.Values)
        {
            if (field.Address.IsRaw)
            {
                (fragments ??= new Dictionary<string, SdtStagedField>(StringComparer.Ordinal)).Add(field.Address.Prefix, field);
            }
        }

        if (fragments is null)
        {
            return;
        }

        Dictionary<string, SdtStagedField>.AlternateLookup<ReadOnlySpan<char>> lookup = fragments.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (SdtStagedField field in _fields.Values)
        {
            CheckWithinFragment(field, lookup, driver);
        }

        if (fragments.TryGetValue(string.Empty, out SdtStagedField? whole) && _childList.Count > 0)
        {
            throw driver.Conflict(this, Math.Max(whole.Ordinal, _childList.Max(child => child.MaxOrdinal)));
        }
    }

    /// <summary>Refuses <paramref name="field"/> when a fragment other than itself sits at one of its prefixes: empty, each <c>/</c> boundary, or whole.</summary>
    private void CheckWithinFragment(SdtStagedField field, Dictionary<string, SdtStagedField>.AlternateLookup<ReadOnlySpan<char>> fragments, SdtStagingDriver driver)
    {
        ReadOnlySpan<char> prefix = field.Address.Prefix;
        driver.Ledger.ChargeWork(SdtLedger.ScanUnits(prefix.Length));
        int end = 0;
        while (true)
        {
            driver.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(end));
            if (fragments.TryGetValue(prefix[..end], out SdtStagedField? fragment) && !ReferenceEquals(fragment, field))
            {
                throw driver.Conflict(this, Math.Max(fragment.Ordinal, field.Ordinal));
            }

            if (end == prefix.Length)
            {
                return;
            }

            int next = prefix[(end + 1)..].IndexOf('/');
            end = next < 0 ? prefix.Length : end + 1 + next;
        }
    }

    /// <summary>Refuses an element that has both a null flavour and a value or value choice (<c>conflict</c>).</summary>
    private void CheckNullFlavour(SdtStagingDriver driver)
    {
        if (Role == SdtStagedObjectRole.Occurrence
            && _fields.Values.FirstOrDefault(field => field.Address.Attribute == SdtRmAttributes.NullFlavour) is { } nullFlavour
            && _singleSlots.TryGetValue(ValueAttribute, out SdtStagingObject? value))
        {
            throw driver.Conflict(this, Math.Max(nullFlavour.Ordinal, value.MaxOrdinal));
        }
    }

    /// <summary>
    /// Returns the children in template order (the position of the node that first reached them), each repeatable node's
    /// occurrences in index order. Indices are dense by now, so they are placed rather than sorted.
    /// </summary>
    private IEnumerable<SdtStagingObject> OrderedChildren(SdtStagingDriver driver)
    {
        var groups = new Dictionary<object, List<SdtStagingObject>>(ReferenceEqualityComparer.Instance);
        var heads = new List<SdtStagingObject>();
        foreach (SdtStagingObject child in _childList)
        {
            object group = (object?)child.Node is { } node && child.Index is not null ? node : child.Identity;
            if (!groups.TryGetValue(group, out List<SdtStagingObject>? members))
            {
                groups.Add(group, members = []);
                heads.Add(child);
            }

            members.Add(child);
        }

        driver.Ledger.ChargeWork((long)heads.Count * Log2(heads.Count));
        heads.Sort(static (left, right) => left.OrderKey != right.OrderKey ? left.OrderKey.CompareTo(right.OrderKey) : left.Sequence.CompareTo(right.Sequence));
        foreach (SdtStagingObject head in heads)
        {
            List<SdtStagingObject> members = groups[(object?)head.Node is { } node && head.Index is not null ? node : head.Identity];
            if (members.Count == 1)
            {
                yield return members[0];
                continue;
            }

            var placed = new SdtStagingObject[members.Count];
            foreach (SdtStagingObject member in members)
            {
                placed[member.Index!.Value] = member;
            }

            foreach (SdtStagingObject member in placed)
            {
                yield return member;
            }
        }
    }

    private readonly record struct ChildKey(object Identity, int Index);

    private sealed class ChildKeyComparer : IEqualityComparer<ChildKey>
    {
        public static ChildKeyComparer Instance { get; } = new();

        public bool Equals(ChildKey x, ChildKey y) => ReferenceEquals(x.Identity, y.Identity) && x.Index == y.Index;

        public int GetHashCode(ChildKey obj) => HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Identity), obj.Index);
    }
}
