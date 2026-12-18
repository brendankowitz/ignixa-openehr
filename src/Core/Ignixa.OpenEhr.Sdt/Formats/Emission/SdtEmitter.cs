// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Construction;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Emission;

/// <summary>
/// Turns a typed composition into the fields of its FLAT and STRUCTURED forms (design section 6, writing). For each
/// retained template node it walks the populated RM attributes its children's routes pass through, matching each list
/// element by node id, RM type and (for same-id siblings) name to one child node or one collapsed level, and accounts
/// every populated registered member of every object: emitted by a route or an allowlisted <c>_</c> field, re-derived
/// identically on read (node id, derived name and archetype details, a reference-free entry subject), or carried by a
/// typed fragment. Planning is post-order: when an object holds anything its fields cannot carry, everything it emitted
/// is discarded and the nearest addressable owner (a retained non-root occurrence; never an element's value slot for
/// the element itself, never the composition) is written as one fragment instead; where no owner can be, the write is
/// refused <c>unrepresentable</c> at the innermost failing RM path. Output order is template order, then occurrence
/// index, then descriptor order. Call-local and not thread-safe.
/// </summary>
internal sealed class SdtEmitter
{
    private const string NameAttribute = "name";
    private const string ArchetypeNodeIdAttribute = "archetype_node_id";
    private const string ArchetypeDetails = SdtRmAttributes.ArchetypeDetails;
    private const string ValueAttribute = "value";
    private const string HistoryOrigin = "history_origin";

    private readonly WebTemplate _template;
    private readonly OperationalTemplate _source;
    private readonly SdtLedger _ledger;
    private readonly SdtValueScope _scope;
    private readonly string _language;
    private readonly List<SdtEmittedField> _fields = [];
    private readonly Dictionary<WebTemplateNode, Dictionary<WebTemplateNode, int>> _positions = new(ReferenceEqualityComparer.Instance);
    private SdtRmPathNode? _failure;

    private SdtEmitter(WebTemplate template, string language, SdtLedger ledger)
    {
        _template = template;
        _source = template.Source!;
        _ledger = ledger;
        _language = language;
        _scope = new SdtValueScope(ledger, language);
    }

    /// <summary>Gets a value indicating whether the composer is written as <c>ctx/composer_self: true</c>.</summary>
    public bool ComposerSelf { get; private set; }

    /// <summary>Gets the emitted fields, in output order.</summary>
    public IReadOnlyList<SdtEmittedField> Fields => _fields;

    /// <summary>
    /// Emits <paramref name="composition"/>, which the caller has checked for template identity, cycles, depth and
    /// mandatory attributes; a composition no fields or fragment can carry is refused <c>unrepresentable</c>.
    /// </summary>
    public static SdtEmitter Emit(Composition composition, WebTemplate template, SdtLedger ledger)
    {
        var emitter = new SdtEmitter(template, composition.Language?.CodeString ?? template.DefaultLanguage, ledger);
        RmTypeInfo info = Info(composition);
        if (!emitter.Structure(composition, info, template.Tree, step: null, [], SdtRmPathNode.Root))
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal: null, emitter._failure?.ToString() ?? SdtIssueCodes.RootPath);
        }

        return emitter;
    }

    /// <summary>
    /// Emits a structural object at a retained node (the composition when <paramref name="step"/> is <see langword="null"/>):
    /// its identity, its children's occurrences in template order and its allowlisted attributes. False, with nothing
    /// emitted, when a member cannot be carried.
    /// </summary>
    private bool Structure(object value, RmTypeInfo info, WebTemplateNode node, WebTemplateRouteStep? step, ImmutableArray<SdtValueStep> at, SdtRmPathNode path)
    {
        int mark = _fields.Count;
        var accounted = new HashSet<string>(StringComparer.Ordinal);
        bool isElement = node.Kind == WebTemplateNodeKind.ElementValue;
        if (value is Locatable locatable && !Identity(locatable, node, step, at, path, accounted))
        {
            return Rewind(mark);
        }

        if (isElement)
        {
            accounted.Add(ValueAttribute);
            if (((Element)value).Value is { } elementValue && !ElementValue(elementValue, node, at, path.Then(ValueAttribute)))
            {
                return Rewind(mark);
            }
        }
        else
        {
            var matches = new List<Match>();
            HistoryMatch? origin = null;
            List<(WebTemplateNode Node, int Step)> routes = [.. node.Children.Select(child => (child, 0))];
            if (!Level(value, info, node, routes, accounted, matches, ref origin, path) || !Occurrences(node, matches, at))
            {
                return Rewind(mark);
            }

            if (origin is { } history && !HistoryOriginField(history, at))
            {
                return Rewind(mark);
            }
        }

        foreach (RmAttributeInfo attribute in info.Attributes)
        {
            _ledger.ChargeWork(1);
            if (accounted.Contains(attribute.Name) || attribute.Get(value) is not { } member || !IsPopulated(member))
            {
                continue;
            }

            if (attribute.Name == SdtRmAttributes.SampleCount && step is not null && member is int count)
            {
                Add(at, SdtRmAttributes.SampleCount, SdtValueToken.Integral(count));
                continue;
            }

            if (SdtRmAttributes.SpellingOf(attribute.Name, info.RmName) is not { } spelling || !Attribute(member, attribute, spelling, at, path.Then(attribute.Name)))
            {
                return Fail(mark, path.Then(attribute.Name));
            }
        }

        return true;
    }

    /// <summary>
    /// Accounts a LOCATABLE's identity: the node id matched its route; a name equal to the derived one is re-derived,
    /// another is written as <c>_name</c>; archetype details equal to the derived ones are re-derived, others are written
    /// as <c>_archetype_details|raw</c> at an archetype root if they keep its archetype and template identity.
    /// </summary>
    private bool Identity(Locatable locatable, WebTemplateNode node, WebTemplateRouteStep? step, ImmutableArray<SdtValueStep> at, SdtRmPathNode path, HashSet<string> accounted)
    {
        accounted.UnionWith([ArchetypeNodeIdAttribute, NameAttribute, ArchetypeDetails]);
        if (locatable.ArchetypeNodeId != SdtLocatableIdentity.NodeId(_source, step))
        {
            return Fail(_fields.Count, path);
        }

        DvText? derived = step is null ? SdtLocatableIdentity.RootName(_source, _language, _template.DefaultLanguage) : SdtLocatableIdentity.NodeName(_template, node, _language);
        if (!Same(locatable.Name, derived))
        {
            RmAttributeInfo name = Info(locatable).FindAttribute(NameAttribute)!;
            if (locatable.Name is null || !Value(at.Then(NameAttribute, true), locatable.Name, SdtValueSlot.Of(name, "DV_TEXT")! with { AcceptsCodedText = true }))
            {
                return Fail(_fields.Count, path.Then(NameAttribute));
            }
        }

        Archetyped? details = SdtLocatableIdentity.Details(_source, step);
        if (!Same(locatable.ArchetypeDetails, details))
        {
            if (details is null || locatable.ArchetypeDetails is not { } actual || !KeepsIdentity(actual, details, step is null))
            {
                return Fail(_fields.Count, path.Then(ArchetypeDetails));
            }

            Add(at.Then(ArchetypeDetails, true), "raw", SdtValueToken.Raw(actual));
        }

        return true;
    }

    /// <summary>The inverse of the read check of explicit archetype details (see <c>SdtMaterializer.CheckDetails</c>).</summary>
    private bool KeepsIdentity(Archetyped actual, Archetyped derived, bool isRoot)
    {
        string? templateId = actual.TemplateId?.Value;
        return actual.ArchetypeId?.Value == derived.ArchetypeId?.Value
            && (isRoot ? templateId == _source.TemplateId : templateId is null || templateId == (derived.TemplateId?.Value ?? _source.TemplateId));
    }

    /// <summary>
    /// Matches the populated attributes of <paramref name="owner"/> that <paramref name="routes"/> pass through (at each
    /// route's step) to child occurrences and collapsed levels. A list's elements must be in the order reading restores
    /// (template order, then occurrence), a collapsed level occurs once, and nothing unmatched may remain.
    /// </summary>
    private bool Level(
        object owner, RmTypeInfo ownerInfo, WebTemplateNode retained, List<(WebTemplateNode Node, int Step)> routes, HashSet<string> accounted, List<Match> matches, ref HistoryMatch? origin, SdtRmPathNode path)
    {
        foreach (IGrouping<string, (WebTemplateNode Node, int Step)> group in routes.GroupBy(route => route.Node.Route[route.Step].Attribute, StringComparer.Ordinal))
        {
            if (ownerInfo.FindAttribute(group.Key) is not { } attribute)
            {
                continue;
            }

            accounted.Add(group.Key);
            if (attribute.Get(owner) is not { } member)
            {
                continue;
            }

            (WebTemplateNode Node, int Step)[] candidates = [.. group];
            IEnumerable elements = attribute.IsContainer ? (IEnumerable)member : new[] { member };
            var levels = new HashSet<object>(ReferenceEqualityComparer.Instance);
            int lastKey = -1;
            int position = 0;
            foreach (object? element in elements)
            {
                _ledger.ChargeWork(1 + candidates.Length);
                SdtRmPathNode elementPath = path.Then(group.Key, attribute.IsContainer ? position++ : null);
                if (element is null)
                {
                    return Fail(_fields.Count, elementPath);
                }

                // A primitive (an action archetype id string) has no registered type; only a value route can take it.
                RmTypeRegistry.TryGetByClrType(element.GetType(), out RmTypeInfo? elementInfo);

                (WebTemplateNode Node, int Step)[] fitting = [.. candidates.Where(route => Fits(route.Node.Route[route.Step], element, elementInfo))];
                (WebTemplateNode Node, int Step)[] occurrences = [.. fitting.Where(route => route.Step == SdtRmPath.ObjectStep(route.Node))];
                int key;
                if (occurrences.Length == fitting.Length && Choose(occurrences, element, elementInfo) is { } node)
                {
                    key = Position(retained, node);
                    matches.Add(new Match(node, element, attribute, elementPath));
                }
                else if (occurrences.Length == 0 && fitting.Length > 0 && elementInfo is not null)
                {
                    WebTemplateRouteStep step = fitting[0].Node.Route[fitting[0].Step];
                    if (fitting.Any(route => !SameStep(route.Node.Route[route.Step], step)) || !levels.Add(step.UseSite ?? (object)step))
                    {
                        return Fail(_fields.Count, elementPath);
                    }

                    key = fitting.Min(route => Position(retained, route.Node));
                    List<(WebTemplateNode Node, int Step)> below = [.. fitting.Select(route => (route.Node, route.Step + 1))];
                    if (!Hidden(element, elementInfo, step, owner, retained, below, matches, ref origin, elementPath))
                    {
                        return false;
                    }
                }
                else
                {
                    return Fail(_fields.Count, elementPath);
                }

                if (key < lastKey)
                {
                    return Fail(_fields.Count, elementPath);
                }

                lastKey = key;
            }
        }

        return true;
    }

    /// <summary>
    /// Accounts a level the template collapses: its identity must be re-derivable (node id, name, archetype details), an
    /// observation's data history carries its origin as <c>history_origin</c>, and everything else must be reached by
    /// the routes below it.
    /// </summary>
    private bool Hidden(
        object element, RmTypeInfo info, WebTemplateRouteStep step, object owner, WebTemplateNode retained, List<(WebTemplateNode Node, int Step)> routes, List<Match> matches, ref HistoryMatch? origin, SdtRmPathNode path)
    {
        _ledger.ChargeNode();
        var accounted = new HashSet<string>(StringComparer.Ordinal);
        if (element is Locatable locatable)
        {
            accounted.UnionWith([ArchetypeNodeIdAttribute, NameAttribute, ArchetypeDetails]);
            if (!Same(locatable.Name, SdtLocatableIdentity.LevelName(_source, step, _language, _template.DefaultLanguage))
                || !Same(locatable.ArchetypeDetails, SdtLocatableIdentity.Details(_source, step)))
            {
                return Fail(_fields.Count, path);
            }
        }

        if (step.Attribute == "data" && owner is Observation && element is History<ItemStructure> history && origin is null)
        {
            accounted.Add("origin");
            origin = history.Origin is { } time ? new HistoryMatch(time, path.Then("origin")) : null;
        }

        if (!Level(element, info, retained, routes, accounted, matches, ref origin, path))
        {
            return false;
        }

        foreach (RmAttributeInfo attribute in info.Attributes)
        {
            _ledger.ChargeWork(1);
            if (!accounted.Contains(attribute.Name) && attribute.Get(element) is { } member && IsPopulated(member))
            {
                return Fail(_fields.Count, path.Then(attribute.Name));
            }
        }

        return true;
    }

    /// <summary>Emits the matched occurrences of <paramref name="retained"/>'s children, in template order, each node's in index order.</summary>
    private bool Occurrences(WebTemplateNode retained, List<Match> matches, ImmutableArray<SdtValueStep> at)
    {
        var byNode = new Dictionary<WebTemplateNode, List<Match>>(ReferenceEqualityComparer.Instance);
        foreach (Match match in matches)
        {
            (byNode.TryGetValue(match.Node, out List<Match>? list) ? list : byNode[match.Node] = []).Add(match);
        }

        foreach (WebTemplateNode node in retained.Children)
        {
            if (!byNode.TryGetValue(node, out List<Match>? occurrences))
            {
                continue;
            }

            if (node.Max != -1 && occurrences.Count > node.Max)
            {
                return Fail(_fields.Count, occurrences[^1].Path);
            }

            bool indexed = node.Max is -1 or > 1;
            for (int index = 0; index < occurrences.Count; index++)
            {
                if (!Occurrence(occurrences[index], at.Then(node.Id, false, indexed ? index : null)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Emits one occurrence: a structure (or, when its fields cannot carry it, its fragment), an element and its value,
    /// or a value node.
    /// </summary>
    private bool Occurrence(Match match, ImmutableArray<SdtValueStep> at)
    {
        _ledger.ChargeNode();
        WebTemplateNode node = match.Node;
        object value = match.Value;
        RmTypeRegistry.TryGetByClrType(value.GetType(), out RmTypeInfo? info);
        if (node.Kind == WebTemplateNodeKind.ElementValue && info is not null)
        {
            int mark = _fields.Count;
            return Structure(value, info, node, node.Route[SdtRmPath.ObjectStep(node)], at, match.Path)
                && (_fields.Count > mark || Presence(value, at) || Fail(mark, match.Path));
        }

        if (node.Kind != WebTemplateNodeKind.ElementChoice && SdtRmAttributes.IsStructural(node.RmType) && info is not null)
        {
            int mark = _fields.Count;
            if (Structure(value, info, node, node.Route[SdtRmPath.ObjectStep(node)], at, match.Path))
            {
                // An occurrence with nothing but derived identity (an empty section) would not be read back at all:
                // its explicit name marks it present (design section 6).
                return _fields.Count > mark || Presence(value, at) || Fail(mark, match.Path);
            }

            // The smallest addressable fragment: this occurrence, as one complete object.
            SdtValueSlot? slot = SdtValueSlot.Of(match.Attribute, node.RmType);
            if (slot?.Logical is { } logical && SdtLogicalTypes.Conforms(value, logical, _ledger))
            {
                _failure = null;
                Add(at, "raw", SdtValueToken.Raw(value));
                return true;
            }

            return false;
        }

        if (node.Kind == WebTemplateNodeKind.ElementChoice)
        {
            return info is not null && SdtValueSlot.ForValueNode(node, info.RmName) is { } choice ? Value(at, value, choice) || Fail(_fields.Count, match.Path) : Fail(_fields.Count, match.Path);
        }

        if (match.Attribute.Name == "subject" && SdtContextInverse.OmitsSubject(value as PartyProxy))
        {
            return true;
        }

        bool self = match.Attribute.Name == "composer" && SdtContextInverse.UsesComposerSelf(value as PartyProxy);
        if (self)
        {
            ComposerSelf = true;
            if (((PartySelf)value).ExternalRef is null)
            {
                return true;
            }
        }

        SdtValueSlot? attributeSlot = SdtValueSlot.Of(match.Attribute, node.RmType) is { } of
            ? of with { Node = node, Constraint = node.Route[^1].Effective, IsPartySelf = self }
            : null;
        return attributeSlot is not null && Value(at, value, attributeSlot) || Fail(_fields.Count, match.Path);
    }

    /// <summary>Emits a LOCATABLE's name as <c>_name</c>, the field that makes an occurrence with no other field present.</summary>
    private bool Presence(object value, ImmutableArray<SdtValueStep> at) =>
        value is Locatable { Name: { } name } locatable
        && Value(at.Then(NameAttribute, true), name, SdtValueSlot.Of(Info(locatable).FindAttribute(NameAttribute)!, "DV_TEXT")! with { AcceptsCodedText = true });

    /// <summary>Emits an element's value with the descriptor of its template branch; a value of no branch cannot be carried.</summary>
    private bool ElementValue(object value, WebTemplateNode node, ImmutableArray<SdtValueStep> at, SdtRmPathNode path)
    {
        RmTypeInfo info = Info(value);
        WebTemplateRouteStep? branch = node.ValueBranches.FirstOrDefault(candidate => candidate.RmType == info.RmName)
            ?? node.ValueBranches.FirstOrDefault(candidate => candidate.RmType is { } type && RmTypeRegistry.TryGet(type, out RmTypeInfo? declared) && SdtLogicalTypes.Conforms(value, declared, _ledger));
        if (node.ValueBranches.Count > 0 && branch is null)
        {
            return Fail(_fields.Count, path);
        }

        SdtValueSlot? slot = SdtValueSlot.ForValueNode(node, branch?.RmType ?? info.RmName);
        return slot is not null && Value(at, value, slot) || Fail(_fields.Count, path);
    }

    /// <summary>Emits an allowlisted attribute (each list position) with its descriptor, or as its own fragment when a leaf's fields would need a sub-path.</summary>
    private bool Attribute(object member, RmAttributeInfo attribute, string spelling, ImmutableArray<SdtValueStep> at, SdtRmPathNode path)
    {
        SdtValueSlot? slot = spelling == SdtRmAttributes.NullFlavour
            ? SdtValueSlot.Of(attribute, "DV_CODED_TEXT") is { } coded ? coded with { Node = SdtNullFlavours.Node } : null
            : SdtValueSlot.Of(attribute, attribute.RmTypeName);
        if (slot is null)
        {
            return false;
        }

        // Reading admits only the openEHR null flavours (SdtNullFlavours) for _null_flavour, its fragment included: any
        // other code has no field form that reads back, and an owner's fragment would only smuggle it past that check.
        if (spelling == SdtRmAttributes.NullFlavour && !(member is DvCodedText flavour && SdtNullFlavours.IsFlavour(flavour)))
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal: null, path.ToString());
        }

        IEnumerable items = attribute.IsContainer ? (IEnumerable)member : new[] { member };
        int index = 0;
        foreach (object? item in items)
        {
            ImmutableArray<SdtValueStep> place = at.Then(spelling, true, attribute.IsContainer ? index++ : null);
            if (item is null || !Value(place, item, slot, leaf: !SdtRmAttributes.TakesSubPath(spelling)))
            {
                return false;
            }
        }

        return true;
    }

    private bool HistoryOriginField(HistoryMatch origin, ImmutableArray<SdtValueStep> at)
    {
        SdtValueSlot slot = SdtValueSlot.Of(RmTypeRegistry.Get("HISTORY").FindAttribute("origin")!, "DV_DATE_TIME")!;
        return Value(at.Then(HistoryOrigin, false), origin.Time, slot, leaf: true, fragment: false) || Fail(_fields.Count, origin.Path);
    }

    /// <summary>
    /// Emits <paramref name="value"/> at <paramref name="at"/> with its descriptor, else as a fragment at its slot. A
    /// <paramref name="leaf"/> slot takes no sub-path: a value whose fields would need one becomes the slot's fragment,
    /// unless <paramref name="fragment"/> is false (the slot takes none). False, with nothing emitted, when neither works.
    /// </summary>
    private bool Value(ImmutableArray<SdtValueStep> at, object value, SdtValueSlot slot, bool leaf = false, bool fragment = true)
    {
        var writer = new SdtValueWriter(_scope);
        (int Fields, int Failures) mark = writer.Mark();
        if (fragment)
        {
            writer.Value([], value, slot);
        }
        else if (!SdtValueCodec.TryWrite(value, slot, writer, []))
        {
            return false;
        }

        if (!writer.SucceededSince(mark) || writer.Fields.IsEmpty)
        {
            return false;
        }

        ImmutableArray<SdtValueField> fields = writer.Fields;
        if (leaf && fields.Any(field => !field.Path.IsEmpty))
        {
            if (!fragment)
            {
                return false;
            }

            writer.Rewind(mark);
            writer.Fragment([], value, slot);
            if (!writer.SucceededSince(mark))
            {
                return false;
            }

            fields = writer.Fields;
        }

        foreach (SdtValueField field in fields)
        {
            _ledger.ChargeWork(1 + at.Length + field.Path.Length);
            _fields.Add(new SdtEmittedField(at.AddRange(field.Path), field.Suffix, field.Value, field.Path.IsEmpty && field.Suffix is null ? slot.Descriptor : null));
        }

        return true;
    }

    /// <summary>
    /// True when <paramref name="element"/> can be the object a route step reaches: its node id is the step's predicate
    /// (for a LOCATABLE) and it conforms to the step's RM type, its logical members included.
    /// </summary>
    private bool Fits(WebTemplateRouteStep step, object element, RmTypeInfo? info)
    {
        if (step.Predicate is { } predicate && (element is not Locatable locatable || locatable.ArchetypeNodeId != predicate))
        {
            return false;
        }

        if (info is null)
        {
            // A primitive fits only a step that is not a registered RM type (a STRING value).
            return step.RmType is not { } primitive || !RmTypeRegistry.TryGet(primitive, out _);
        }

        return step.RmType is not { } type || (RmTypeRegistry.TryGet(type, out RmTypeInfo? declared) ? info.Conforms(declared.RmGenericName) && SdtLogicalTypes.Conforms(element, declared, _ledger) : info.Conforms(type));
    }

    /// <summary>
    /// Chooses the node of an element several child nodes fit: the value choice of exactly its type, else the one whose
    /// derived name is the element's name (same-id siblings told apart by name).
    /// </summary>
    private WebTemplateNode? Choose((WebTemplateNode Node, int Step)[] candidates, object element, RmTypeInfo? info)
    {
        if (candidates.Length == 1)
        {
            return candidates[0].Node;
        }

        if (candidates.Length == 0)
        {
            return null;
        }

        (WebTemplateNode Node, int Step)[] exact = [.. candidates.Where(route => route.Node.Route[route.Step].RmType == info?.RmName)];
        if (exact.Length == 1)
        {
            return exact[0].Node;
        }

        if (element is Locatable { Name.Value: { } name })
        {
            (WebTemplateNode Node, int Step)[] named = [.. candidates.Where(route => SdtLocatableIdentity.NodeName(_template, route.Node, _language)?.Value == name)];
            return named.Length == 1 ? named[0].Node : null;
        }

        return null;
    }

    private static bool SameStep(WebTemplateRouteStep left, WebTemplateRouteStep right) =>
        ReferenceEquals(left, right) || (left.UseSite is not null && ReferenceEquals(left.UseSite, right.UseSite));

    private int Position(WebTemplateNode retained, WebTemplateNode node)
    {
        if (!_positions.TryGetValue(retained, out Dictionary<WebTemplateNode, int>? positions))
        {
            _ledger.ChargeWork(retained.Children.Count);
            positions = new Dictionary<WebTemplateNode, int>(ReferenceEqualityComparer.Instance);
            for (int index = 0; index < retained.Children.Count; index++)
            {
                positions[retained.Children[index]] = index;
            }

            _positions[retained] = positions;
        }

        return positions[node];
    }

    /// <summary>
    /// True when both are absent or equal member by member through their registered attributes, an empty list counting as
    /// absent as in canonical JSON. Each pair of strings is charged as text before it is compared and nothing is
    /// serialized, so a value with no canonical form (an unpaired surrogate) only differs; the preflight has bounded the
    /// graph's depth and refused cycles.
    /// </summary>
    private bool Same(object? actual, object? derived)
    {
        var pending = new Stack<(object? Left, object? Right)>();
        pending.Push((actual, derived));
        while (pending.TryPop(out (object? Left, object? Right) pair))
        {
            _ledger.ChargeWork(1);
            if (IsAbsent(pair.Left) || IsAbsent(pair.Right))
            {
                if (IsAbsent(pair.Left) && IsAbsent(pair.Right))
                {
                    continue;
                }

                return false;
            }

            object left = pair.Left!;
            object right = pair.Right!;
            if (left.GetType() != right.GetType())
            {
                return false;
            }

            switch (left)
            {
                case string text:
                    _ledger.ChargeText((long)text.Length + ((string)right).Length);
                    if (!string.Equals(text, (string)right, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    break;
                case byte[] octets:
                    _ledger.ChargeWork(SdtLedger.ScanUnits(octets.Length));
                    if (!octets.AsSpan().SequenceEqual((byte[])right))
                    {
                        return false;
                    }

                    break;
                case IList list:
                    var other = (IList)right;
                    if (list.Count != other.Count)
                    {
                        return false;
                    }

                    _ledger.ChargeWork(list.Count);
                    for (int index = 0; index < list.Count; index++)
                    {
                        pending.Push((list[index], other[index]));
                    }

                    break;
                case var scalar when scalar.GetType().IsValueType:
                    if (!scalar.Equals(right))
                    {
                        return false;
                    }

                    break;
                default:
                    if (!RmTypeRegistry.TryGetByClrType(left.GetType(), out RmTypeInfo? info))
                    {
                        return false;
                    }

                    _ledger.ChargeWork(info.Attributes.Count);
                    foreach (RmAttributeInfo attribute in info.Attributes)
                    {
                        pending.Push((attribute.Get(left), attribute.Get(right)));
                    }

                    break;
            }
        }

        return true;
    }

    private static bool IsAbsent(object? member) => member is null or ICollection { Count: 0 };

    private void Add(ImmutableArray<SdtValueStep> at, string? suffix, SdtValueToken value)
    {
        _ledger.ChargeWork(1 + at.Length);
        _fields.Add(new SdtEmittedField(at, suffix, value));
    }

    /// <summary>Discards everything emitted since <paramref name="mark"/>; false.</summary>
    private bool Rewind(int mark)
    {
        _fields.RemoveRange(mark, _fields.Count - mark);
        return false;
    }

    /// <summary>Records <paramref name="path"/> as the innermost member that cannot be carried, then rewinds; false.</summary>
    private bool Fail(int mark, SdtRmPathNode path)
    {
        _failure ??= path;
        return Rewind(mark);
    }

    private static bool IsPopulated(object member) => member switch
    {
        ICollection collection => collection.Count > 0,
        _ => true,
    };

    private static RmTypeInfo Info(object value) =>
        RmTypeRegistry.TryGetByClrType(value.GetType(), out RmTypeInfo? info) ? info : throw new InvalidOperationException("Preflight admits registered types only.");

    /// <summary>An element of a populated attribute matched to the child node it is an occurrence of.</summary>
    private sealed record Match(WebTemplateNode Node, object Value, RmAttributeInfo Attribute, SdtRmPathNode Path);

    /// <summary>The origin of an observation's collapsed data history, written as <c>history_origin</c>.</summary>
    private sealed record HistoryMatch(DvDateTime Time, SdtRmPathNode Path);
}
