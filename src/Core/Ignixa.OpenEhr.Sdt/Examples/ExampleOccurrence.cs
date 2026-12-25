// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// Plans how many occurrences of each child one structural occurrence of an example holds. The children are arranged as
/// the RM objects their routes pass through: the occurrence itself, then each level the web template collapses (a
/// history, an item structure, a lone event), each with its attributes and their members (children, or deeper levels).
/// Presence is decided first: the occurrence is present, and a collapsed level only when its attribute (existence,
/// cardinality, RM mandatory) requires a member. A child's own minimum occurs densely within a present level, never as
/// a reason for its level to occur; an object generated under several names counts once. Then, from the occurrence down
/// through every present level, each attribute the template (existence, cardinality) or
/// the RM (mandatory, its own cardinality) requires gets members in template order until it has enough: a child is
/// repeated up to its maximum, or a collapsed level is made present with its own minima, else a member of an attribute
/// it requires, else (it requiring nothing) its first feasible descendant. A child that failed
/// as such a filler is excluded and the plan is made again; a requirement no remaining member meets is refused. A
/// present level with a mandatory attribute nothing can supply, or an archetype slot that must occur, is refused
/// (<c>unsupported-branch</c>). Every step is charged. Call-local.
/// </summary>
internal sealed class ExampleOccurrence
{
    private readonly SdtLedger _ledger;
    private readonly IReadOnlyList<WebTemplateNode> _children;
    private readonly Level _root;
    private readonly List<Level> _levels = [];
    private readonly List<Group> _groups = [];
    private readonly Group?[] _groupOf;
    private readonly long[] _counts;
    private readonly bool[] _forced;
    private readonly bool[] _excluded;
    private readonly ExampleDisposition[] _dispositions;

    // Whether the last attempt to add a member met a level it could not hold (see Blocked).
    private bool _blockedFill;

    /// <param name="ledger">The call's budget.</param>
    /// <param name="node">The structural node of the occurrence.</param>
    /// <param name="type">The node's resolved RM type (<see cref="ExampleRules.Type"/>), or <see langword="null"/> when unregistered.</param>
    /// <param name="site">The node's own constraint object, after references are resolved, or <see langword="null"/> for a synthetic node.</param>
    /// <param name="minimum">The least count of a child beyond its template minimum (the event context of an event composition), or <see langword="null"/>.</param>
    public ExampleOccurrence(SdtLedger ledger, WebTemplateNode node, RmTypeInfo? type, CObject? site, Func<WebTemplateNode, long>? minimum = null)
    {
        // The plan's arrays are as wide as the node: they are charged before they are allocated.
        ledger.ChargeWork(1 + (long)node.Children.Count);
        _ledger = ledger;
        _children = node.Children;
        _groupOf = new Group?[_children.Count];
        _counts = new long[_children.Count];
        _forced = new bool[_children.Count];
        _excluded = new bool[_children.Count];
        _dispositions = new ExampleDisposition[_children.Count];
        _root = new Level(node, type, site);
        _levels.Add(_root);
        for (int index = 0; index < _children.Count; index++)
        {
            WebTemplateNode child = _children[index];
            ExampleDisposition disposition = ExampleRules.Disposition(ledger, node, child);
            _dispositions[index] = disposition;
            if (disposition == ExampleDisposition.Skip)
            {
                continue;
            }

            int objectStep = SdtRmPath.ObjectStep(child);
            Level level = _root;
            for (int step = 0; step < objectStep; step++)
            {
                ledger.ChargeWork(1);
                level = level.Slot(child.Route[step]).Sublevel(child.Route[step], _levels, ledger);
            }

            ledger.ChargeWork(1);
            WebTemplateRouteStep own = child.Route[objectStep];
            Group group = level.Slot(own).Group(own, disposition);
            if (group.Children.Count == 0)
            {
                _groups.Add(group);
            }

            group.Add(index, Math.Max(child.Min, minimum?.Invoke(child) ?? 0), ExampleRules.Max(child));
            _groupOf[index] = group;
        }
    }

    /// <summary>Gets the planned count of the child at <paramref name="index"/>.</summary>
    public long Count(int index) => _counts[index];

    /// <summary>Whether the child at <paramref name="index"/> occurs for its own minimum, so that its refusal is the occurrence's.</summary>
    public bool IsForced(int index) => _forced[index];

    /// <summary>Whether the child at <paramref name="index"/> is one the example writes.</summary>
    public bool IsEmitted(int index) => _dispositions[index] == ExampleDisposition.Emit;

    /// <summary>Excludes the child at <paramref name="index"/>, which failed as a filler, from later plans.</summary>
    public void Exclude(int index) => _excluded[index] = true;

    /// <summary>
    /// Plans the counts afresh without the excluded children; refuses a requirement nothing can meet. Only the occurrence
    /// itself is present at first: a collapsed level becomes present only when its attribute requires a member, and a
    /// child's own minimum applies only within a present level. Each plan is charged its width before it clears the
    /// previous one, which covers the caller's rescan of the counts (one per child) as well.
    /// </summary>
    public void Plan()
    {
        _ledger.ChargeWork((long)_children.Count + _groups.Count + _levels.Count);
        Array.Clear(_counts);
        Array.Clear(_forced);
        foreach (Group group in _groups)
        {
            group.Total = 0;
        }

        foreach (Level level in _levels)
        {
            level.IsPresent = false;
        }

        _ = Enter(_root);
        while (Satisfy(_root))
        {
        }
    }

    /// <summary>Makes <paramref name="level"/> present and gives each child directly in it its own minimum; returns whether any child got one.</summary>
    private bool Enter(Level level)
    {
        level.IsPresent = true;
        bool seeded = false;
        foreach (Slot slot in level.Slots)
        {
            foreach (object member in slot.Members)
            {
                _ledger.ChargeWork(1);
                if (member is Group { Disposition: ExampleDisposition.Emit, Minimum: > 0 } group)
                {
                    if (group.Minimum > group.Maximum)
                    {
                        throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
                    }

                    int first = group.Children[0];
                    Seed(first, group.Minimum);
                    _forced[first] = true;
                    seeded = true;
                }
            }
        }

        return seeded;
    }

    /// <summary>Meets the requirements of a present level and of every present level below it; returns whether anything was added.</summary>
    private bool Satisfy(Level level)
    {
        _ledger.ChargeWork(1);
        if (Blocked(level))
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsupportedBranch);
        }

        bool added = false;
        foreach (Slot slot in level.Slots)
        {
            long need = Need(level, slot);
            long upper = ExampleRules.Upper(slot.Constraint?.Cardinality?.Interval);
            while (Have(slot) < need)
            {
                _blockedFill = false;
                if (Have(slot) >= upper || !Add(slot))
                {
                    // A required level that needs an archetype slot filler has no example form, rather than no room.
                    throw ExampleIssueCodes.Refuse(_blockedFill ? ExampleIssueCodes.UnsupportedBranch : ExampleIssueCodes.UnsatisfiableConstraint);
                }

                added = true;
            }

            // Members whose own minima together exceed the attribute's cardinality cannot all occur.
            if (Have(slot) > upper)
            {
                throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
            }

            foreach (Level sublevel in slot.Members.OfType<Level>())
            {
                if (sublevel.IsPresent)
                {
                    added |= Satisfy(sublevel);
                }
            }
        }

        return added;
    }

    /// <summary>
    /// The members <paramref name="slot"/> needs: one for a required single attribute; for a container that is required
    /// or holds anything, at least one when required and its template and RM cardinality minima.
    /// </summary>
    private long Need(Level level, Slot slot)
    {
        _ledger.ChargeWork(1);
        RmAttributeInfo? attribute = level.Type?.FindAttribute(slot.Name);
        bool required = ExampleRules.Lower(slot.Constraint?.Existence) >= 1 || attribute?.IsMandatory == true;
        bool container = attribute?.IsContainer ?? slot.Constraint?.IsMultiple ?? false;
        if (!container)
        {
            return required ? 1 : 0;
        }

        if (!required && Have(slot) == 0)
        {
            return 0;
        }

        long cardinality = ExampleRules.Lower(slot.Constraint?.Cardinality?.Interval);
        long rm = attribute is { IsMandatory: true, CardinalityLower: { } lower } ? lower : 0;
        return Math.Max(Math.Max(required ? 1 : 0, cardinality), rm);
    }

    /// <summary>The members of <paramref name="slot"/> an example holds: written children, a reader-filled child, each present level.</summary>
    private long Have(Slot slot)
    {
        long have = 0;
        foreach (object member in slot.Members)
        {
            _ledger.ChargeWork(1);
            have += member switch
            {
                Group { Disposition: ExampleDisposition.Reader } => 1,
                Group group => group.Total,
                Level { IsPresent: true } => 1,
                _ => 0,
            };
        }

        return have;
    }

    /// <summary>Adds one member to <paramref name="slot"/>: one more of the first child with room, else a filled level not yet present.</summary>
    private bool Add(Slot slot)
    {
        foreach (object member in slot.Members)
        {
            _ledger.ChargeWork(1);
            if (member is Group { Disposition: ExampleDisposition.Emit } group && group.Total < group.Maximum && Feasible(group) is { } child)
            {
                Increment(child);
                return true;
            }

            if (member is Level { IsPresent: false } level && Fill(level))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Makes <paramref name="level"/> present with its own minima; else with one member of its first attribute short of
    /// what it requires, and the rest of its requirements are met when it is satisfied; else, when it requires nothing,
    /// with its first feasible member, depth first, since a present level needs a field. False when it cannot be.
    /// </summary>
    private bool Fill(Level level)
    {
        _ledger.ChargeWork(1);
        if (Blocked(level))
        {
            _blockedFill = true;
            return false;
        }

        if (Enter(level))
        {
            return true;
        }

        // A required attribute is met first: an optional descendant listed before it is never entered for the level's sake.
        foreach (Slot slot in level.Slots)
        {
            if (Have(slot) < Need(level, slot))
            {
                if (Add(slot))
                {
                    return true;
                }

                level.IsPresent = false;
                return false;
            }
        }

        foreach (Slot slot in level.Slots)
        {
            foreach (object member in slot.Members)
            {
                _ledger.ChargeWork(1);
                if (member is Group { Disposition: ExampleDisposition.Emit } group && Feasible(group) is { } child)
                {
                    Increment(child);
                    return true;
                }

                if (member is Level sublevel && !sublevel.IsPresent && Fill(sublevel))
                {
                    return true;
                }
            }
        }

        level.IsPresent = false;
        return false;
    }

    /// <summary>A level the example cannot hold: it requires a slot filler, or a mandatory RM attribute that nothing supplies.</summary>
    private bool Blocked(Level level)
    {
        level.RequiresSlot ??= RequiresSlot(level.Site);
        if (level.RequiresSlot.Value)
        {
            return true;
        }

        if (level.Type is not { } type)
        {
            return false;
        }

        foreach (RmAttributeInfo attribute in type.Attributes)
        {
            _ledger.ChargeWork(1);
            if (attribute.IsMandatory && !ExampleRules.ReaderSupplies(type, attribute.Name) && !level.HasSlot(attribute.Name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="site"/> holds an archetype slot that must occur: a filler the template does not name. Each attribute is charged before it is scanned.</summary>
    private bool RequiresSlot(CObject? site)
    {
        foreach (CAttribute attribute in site?.Children ?? [])
        {
            _ledger.ChargeWork(1 + (long)attribute.Children.Count);
            if (attribute.Children.Any(child => child is ArchetypeSlot slot && ExampleRules.Lower(slot.Occurrences) >= 1))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gives the child at <paramref name="child"/> the count <paramref name="count"/>, keeping its group's total.</summary>
    private void Seed(int child, long count)
    {
        _groupOf[child]!.Total += count - _counts[child];
        _counts[child] = count;
    }

    /// <summary>Gives the child at <paramref name="child"/> one more occurrence, keeping its group's total.</summary>
    private void Increment(int child)
    {
        _counts[child]++;
        _groupOf[child]!.Total++;
    }

    /// <summary>
    /// The first child of <paramref name="group"/> not excluded and below its maximum; the names of one object share its
    /// occurrences. Each child is charged before it is scanned: a replan scans past every name already excluded.
    /// </summary>
    private int? Feasible(Group group)
    {
        foreach (int child in group.Children)
        {
            _ledger.ChargeWork(1);
            if (!_excluded[child] && _counts[child] < ExampleRules.Max(_children[child]))
            {
                return child;
            }
        }

        return null;
    }

    /// <summary>An RM object an occurrence's children pass through: the occurrence itself or a collapsed level.</summary>
    /// <param name="identity">What the level is one per: its node for the occurrence, else its route identity (see <see cref="Slot.Sublevel"/>).</param>
    /// <param name="type">The object's resolved RM type, or <see langword="null"/> when unregistered; resolved once, when the level is created.</param>
    /// <param name="site">The object's own constraint, after internal references are resolved.</param>
    private sealed class Level(object identity, RmTypeInfo? type, CObject? site)
    {
        // The attributes of this level by name, so that finding one is not a scan.
        private readonly Dictionary<string, Slot> _slots = new(StringComparer.Ordinal);

        public object Identity { get; } = identity;

        public RmTypeInfo? Type { get; } = type;

        public CObject? Site { get; } = site;

        public List<Slot> Slots { get; } = [];

        /// <summary>Gets or sets whether the plan holds this level: the occurrence always, a collapsed level once a requirement fills it.</summary>
        public bool IsPresent { get; set; }

        /// <summary>Gets or sets whether <see cref="Site"/> holds an archetype slot that must occur; <see langword="null"/> until first needed.</summary>
        public bool? RequiresSlot { get; set; }

        /// <summary>Whether this level has the attribute <paramref name="name"/>.</summary>
        public bool HasSlot(string name) => _slots.ContainsKey(name);

        /// <summary>The attribute of this level a route step names, created on first use in template order.</summary>
        public Slot Slot(WebTemplateRouteStep step)
        {
            if (!_slots.TryGetValue(step.Attribute, out Slot? slot))
            {
                slot = new Slot(step.Attribute, step.Constraint);
                _slots.Add(step.Attribute, slot);
                Slots.Add(slot);
            }

            return slot;
        }
    }

    /// <summary>One attribute of a level and its members in template order: groups of children and deeper levels.</summary>
    private sealed class Slot(string name, CAttribute? constraint)
    {
        public string Name { get; } = name;

        public CAttribute? Constraint { get; } = constraint;

        // The groups of this attribute by the constraint object they were generated from, and its levels by route
        // identity, so that finding one is not a scan.
        private readonly Dictionary<CObject, Group> _groups = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, Level> _levels = new(ReferenceEqualityComparer.Instance);

        public List<object> Members { get; } = [];

        /// <summary>
        /// The collapsed level a route step reaches through this attribute, one per route identity: the step's use site
        /// (an internal reference itself, not its target, so that every child reached through one reference shares one
        /// object), else its attribute constraint, else the step; the identity staging gives the level's object.
        /// </summary>
        public Level Sublevel(WebTemplateRouteStep step, List<Level> levels, SdtLedger ledger)
        {
            object identity = (object?)step.UseSite ?? (object?)step.Constraint ?? step;
            if (!_levels.TryGetValue(identity, out Level? level))
            {
                level = new Level(identity, ExampleRules.Type(ledger, step.RmType ?? string.Empty), step.Effective ?? step.UseSite);
                _levels.Add(identity, level);
                Members.Add(level);
                levels.Add(level);
            }

            return level;
        }

        /// <summary>The group of the children generated from one constraint object (one per listed name), or a new one.</summary>
        public Group Group(WebTemplateRouteStep step, ExampleDisposition disposition)
        {
            Group? group = step.UseSite is null ? null : _groups.GetValueOrDefault(step.UseSite);
            if (group is null)
            {
                group = new Group(disposition);
                Members.Add(group);
                if (step.UseSite is not null)
                {
                    _groups.Add(step.UseSite, group);
                }
            }

            return group;
        }
    }

    /// <summary>The children generated from one constraint object: they share its occurrences.</summary>
    private sealed class Group(ExampleDisposition disposition)
    {
        public ExampleDisposition Disposition { get; } = disposition;

        public List<int> Children { get; } = [];

        public long Minimum { get; private set; }

        public long Maximum { get; private set; } = long.MaxValue;

        /// <summary>Gets or sets the planned occurrences of the group's children together, kept as their counts change.</summary>
        public long Total { get; set; }

        public void Add(int child, long minimum, long maximum)
        {
            Children.Add(child);
            Minimum = Math.Max(Minimum, minimum);
            Maximum = Children.Count == 1 ? maximum : Math.Min(Maximum, maximum);
        }
    }
}
