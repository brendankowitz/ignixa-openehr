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
/// A child's own minimum occurs densely; an object generated under several names counts once. Then, from the
/// occurrence down through every level that holds something, each attribute the template (existence, cardinality) or
/// the RM (mandatory, its own cardinality) requires gets members in template order until it has enough: a child is
/// repeated up to its maximum, or a collapsed level is filled with its first feasible descendant. A child that failed
/// as such a filler is excluded and the plan is made again; a requirement no remaining member meets is refused. A
/// present level with a mandatory attribute nothing can supply, or an archetype slot that must occur, is refused
/// (<c>unsupported-branch</c>). Every step is charged. Call-local.
/// </summary>
internal sealed class ExampleOccurrence
{
    private readonly SdtLedger _ledger;
    private readonly WebTemplateNode[] _children;
    private readonly Level _root;
    private readonly List<Group> _groups = [];
    private readonly long[] _counts;
    private readonly bool[] _forced;
    private readonly bool[] _excluded;
    private readonly ExampleDisposition[] _dispositions;

    /// <param name="ledger">The call's budget.</param>
    /// <param name="node">The structural node of the occurrence.</param>
    /// <param name="site">The node's own constraint object, after references are resolved, or <see langword="null"/> for a synthetic node.</param>
    /// <param name="minimum">The least count of a child beyond its template minimum (the event context of an event composition), or <see langword="null"/>.</param>
    public ExampleOccurrence(SdtLedger ledger, WebTemplateNode node, CObject? site, Func<WebTemplateNode, long>? minimum = null)
    {
        _ledger = ledger;
        _children = [.. node.Children];
        _counts = new long[_children.Length];
        _forced = new bool[_children.Length];
        _excluded = new bool[_children.Length];
        _dispositions = new ExampleDisposition[_children.Length];
        _root = new Level(node.RmType, site);
        ledger.ChargeWork(1 + _children.Length);
        for (int index = 0; index < _children.Length; index++)
        {
            WebTemplateNode child = _children[index];
            ExampleDisposition disposition = ExampleRules.Disposition(node, child);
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
                level = level.Slot(child.Route[step]).Sublevel(child.Route[step]);
            }

            ledger.ChargeWork(1);
            WebTemplateRouteStep own = child.Route[objectStep];
            Group group = level.Slot(own).Group(own, disposition, _groups);
            group.Add(index, Math.Max(child.Min, minimum?.Invoke(child) ?? 0), ExampleRules.Max(child));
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

    /// <summary>Plans the counts afresh without the excluded children; refuses a requirement nothing can meet.</summary>
    public void Plan()
    {
        Array.Clear(_counts);
        Array.Clear(_forced);
        foreach (Group group in _groups)
        {
            _ledger.ChargeWork(1);
            if (group.Disposition == ExampleDisposition.Emit && group.Minimum > 0)
            {
                int first = group.Children[0];
                if (group.Minimum > group.Maximum)
                {
                    throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
                }

                _counts[first] = group.Minimum;
                _forced[first] = true;
            }
        }

        while (Satisfy(_root))
        {
        }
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
                if (Have(slot) >= upper || !Add(slot))
                {
                    throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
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
                if (Present(sublevel))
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
        RmAttributeInfo? attribute = RmTypeRegistry.TryGet(level.RmType, out RmTypeInfo? type) ? type.FindAttribute(slot.Name) : null;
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
                Group group => Sum(group),
                Level level => Present(level) ? 1 : 0,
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
            if (member is Group { Disposition: ExampleDisposition.Emit } group && Sum(group) < group.Maximum && Feasible(group) is { } child)
            {
                _counts[child]++;
                return true;
            }

            if (member is Level level && !Present(level) && Fill(level))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Makes <paramref name="level"/> present with its first feasible member, depth first; false when none can be.</summary>
    private bool Fill(Level level)
    {
        _ledger.ChargeWork(1);
        if (Blocked(level))
        {
            return false;
        }

        foreach (Slot slot in level.Slots)
        {
            foreach (object member in slot.Members)
            {
                _ledger.ChargeWork(1);
                if (member is Group { Disposition: ExampleDisposition.Emit } group && Feasible(group) is { } child)
                {
                    _counts[child]++;
                    return true;
                }

                if (member is Level sublevel && Fill(sublevel))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>A level the example cannot hold: it requires a slot filler, or a mandatory RM attribute that nothing supplies.</summary>
    private bool Blocked(Level level)
    {
        if (ExampleRules.HasRequiredSlot(level.Site))
        {
            return true;
        }

        if (!RmTypeRegistry.TryGet(level.RmType, out RmTypeInfo? type))
        {
            return false;
        }

        foreach (RmAttributeInfo attribute in type.Attributes)
        {
            _ledger.ChargeWork(1);
            if (attribute.IsMandatory && !ExampleRules.ReaderSupplies(level.RmType, attribute.Name) && !level.Slots.Any(slot => slot.Name == attribute.Name))
            {
                return true;
            }
        }

        return false;
    }

    private bool Present(Level level)
    {
        foreach (Slot slot in level.Slots)
        {
            foreach (object member in slot.Members)
            {
                _ledger.ChargeWork(1);
                if ((member is Group { Disposition: ExampleDisposition.Emit } group && Sum(group) > 0) || (member is Level sublevel && Present(sublevel)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private long Sum(Group group)
    {
        long sum = 0;
        foreach (int child in group.Children)
        {
            sum += _counts[child];
        }

        return sum;
    }

    /// <summary>The first child of <paramref name="group"/> not excluded and below its maximum; the names of one object share its occurrences.</summary>
    private int? Feasible(Group group)
    {
        foreach (int child in group.Children)
        {
            if (!_excluded[child] && _counts[child] < ExampleRules.Max(_children[child]))
            {
                return child;
            }
        }

        return null;
    }

    /// <summary>An RM object an occurrence's children pass through: the occurrence itself or a collapsed level.</summary>
    private sealed class Level(string rmType, CObject? site)
    {
        public string RmType { get; } = rmType;

        public CObject? Site { get; } = site;

        public List<Slot> Slots { get; } = [];

        /// <summary>The attribute of this level a route step names, created on first use in template order.</summary>
        public Slot Slot(WebTemplateRouteStep step)
        {
            Slot? slot = Slots.FirstOrDefault(candidate => candidate.Name == step.Attribute);
            if (slot is null)
            {
                slot = new Slot(step.Attribute, step.Constraint);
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

        public List<object> Members { get; } = [];

        /// <summary>The collapsed level a route step reaches through this attribute, one per constraint object.</summary>
        public Level Sublevel(WebTemplateRouteStep step)
        {
            Level? level = Members.OfType<Level>().FirstOrDefault(candidate => ReferenceEquals(candidate.Site, step.UseSite ?? step.Effective));
            if (level is null)
            {
                level = new Level(step.RmType ?? string.Empty, step.Effective ?? step.UseSite);
                Members.Add(level);
            }

            return level;
        }

        /// <summary>The group of the children generated from one constraint object (one per listed name), or a new one.</summary>
        public Group Group(WebTemplateRouteStep step, ExampleDisposition disposition, List<Group> groups)
        {
            Group? group = step.UseSite is null ? null : Members.OfType<Group>().FirstOrDefault(candidate => ReferenceEquals(candidate.Site, step.UseSite));
            if (group is null)
            {
                group = new Group(step.UseSite, disposition);
                Members.Add(group);
                groups.Add(group);
            }

            return group;
        }
    }

    /// <summary>The children generated from one constraint object: they share its occurrences.</summary>
    private sealed class Group(CObject? site, ExampleDisposition disposition)
    {
        public CObject? Site { get; } = site;

        public ExampleDisposition Disposition { get; } = disposition;

        public List<int> Children { get; } = [];

        public long Minimum { get; private set; }

        public long Maximum { get; private set; } = long.MaxValue;

        public void Add(int child, long minimum, long maximum)
        {
            Children.Add(child);
            Minimum = Math.Max(Minimum, minimum);
            Maximum = Children.Count == 1 ? maximum : Math.Min(Maximum, maximum);
        }
    }
}
