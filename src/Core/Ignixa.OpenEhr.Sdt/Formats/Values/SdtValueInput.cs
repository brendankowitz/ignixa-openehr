// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The fields of one value slot, as a descriptor reads them: its own parts by key (<c>""</c> bare, <c>|magnitude</c>,
/// <c>|raw</c>) and the inputs below each sub-path segment (<c>_normal_range</c>, <c>_mapping:0</c>) or bound template node
/// (an interval's <c>lower</c>). Built once from the staged object or attribute, charged per field and level; the
/// descriptor checks the parts it reads against its <see cref="SdtValueShape"/> before decoding any of them, so no field
/// is silently left over. Call-local and not thread-safe.
/// </summary>
internal sealed class SdtValueInput
{
    /// <summary>The own key of a canonical fragment.</summary>
    public const string RawKey = "|raw";

    private readonly Dictionary<string, SdtStagedField> _own = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Key, int Index), SdtValueInput> _childByKey = [];
    private readonly List<Entry> _children = [];

    private SdtValueInput(string path, int depth, WebTemplateNode? node, CObject? constraint)
    {
        Path = path;
        Depth = depth;
        Node = node;
        Constraint = constraint;
    }

    /// <summary>Gets the diagnostic path of the value: registered attribute names and list positions.</summary>
    public string Path { get; private set; }

    /// <summary>Gets the number of JSON containers that enclose the value's object in canonical JSON.</summary>
    public int Depth { get; private set; }

    /// <summary>Gets the template node that a bound child (an interval's <c>lower</c>) came from, if any.</summary>
    public WebTemplateNode? Node { get; }

    /// <summary>Gets the effective constraint of a bound child, if any.</summary>
    public CObject? Constraint { get; }

    /// <summary>Gets the highest property visit of any field of the value, or -1 for none.</summary>
    public int Ordinal { get; private set; } = -1;

    /// <summary>Gets the canonical fragment that replaces the whole value, if any; binding refuses it beside any other field.</summary>
    public SdtStagedField? Raw => _own.GetValueOrDefault(RawKey);

    /// <summary>Gets a value indicating whether the value has no field at all.</summary>
    public bool IsEmpty => _own.Count == 0 && _children.Count == 0;

    /// <summary>
    /// Returns the input of a staged value (an element's value, a value choice or a bound node): its fields and the bound
    /// nodes below it. <paramref name="depth"/> is the number of JSON containers enclosing the value in canonical JSON.
    /// </summary>
    public static SdtValueInput FromStaged(SdtStagedObject value, string path, int depth, SdtLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(value);
        var input = new SdtValueInput(path, depth, value.Node, value.Step?.Effective);
        input.AddObject(value, ledger);
        return input;
    }

    /// <summary>
    /// Returns the input of attribute <paramref name="attribute"/> (list position <paramref name="index"/>) of a staged
    /// object: the fields addressed to it, such as an element's <c>_name</c>.
    /// </summary>
    public static SdtValueInput FromAttribute(SdtStagedObject owner, string attribute, int? index, string path, int depth, SdtLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var input = new SdtValueInput(path, depth, null, null);
        foreach (SdtStagedField field in owner.Fields)
        {
            ledger.ChargeWork(1, field.Ordinal);
            if (field.Address.Attribute == attribute && field.Address.AttributeIndex == index)
            {
                input.Add(field, attributeOwned: true, ledger);
            }
        }

        return input;
    }

    /// <summary>
    /// Returns the input of one <c>ctx/</c> family (one index of an indexed family): its suffixes are own parts, a field
    /// without suffixes the bare value. <paramref name="path"/> is where refusals point, usually <c>/</c>.
    /// </summary>
    public static SdtValueInput FromContext(IEnumerable<SdtStagedContextField> fields, string path, SdtLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var input = new SdtValueInput(path, 0, null, null);
        foreach (SdtStagedContextField field in fields)
        {
            SdtFieldAddress address = SdtFieldAddress.Create(null, null, [], field.Suffixes, isRaw: false, ledger, field.Ordinal);
            input.Add(new SdtStagedField(address, field.Value, field.Ordinal), attributeOwned: false, ledger);
        }

        return input;
    }

    /// <summary>
    /// Refuses the lowest-ordinal part that <paramref name="shape"/> does not read: a suffix (<c>unknown-suffix</c>), a
    /// bare value or segment (<c>unknown-key</c>).
    /// </summary>
    public void Expect(SdtValueShape shape)
    {
        SdtStagedField? unknownField = null;
        string? unknownKey = null;
        Entry? unknownChild = null;
        int lowest = int.MaxValue;
        foreach ((string key, SdtStagedField field) in _own)
        {
            if (!shape.ReadsOwn(key) && field.Ordinal < lowest)
            {
                (unknownField, unknownKey, lowest) = (field, key, field.Ordinal);
            }
        }

        foreach (Entry child in _children)
        {
            int ordinal = child.Step?.Ordinal ?? child.Input.Ordinal;
            if (!shape.Children.Contains(child.Key) && ordinal < lowest)
            {
                (unknownField, unknownChild, lowest) = (null, child, ordinal);
            }
        }

        if (unknownChild is not null)
        {
            throw SdtRefusals.Refuse(
                SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, lowest, Path, unknownChild.Step is null ? null : SdtIssueKind.Segment, unknownChild.Step?.Span);
        }

        if (unknownField is not null)
        {
            // A suffix key starts with '|'; an attribute field that reached a value's own parts keeps its full key.
            throw unknownKey is ['|', ..] && unknownField.Address.Suffixes is [var suffix, ..]
                ? SdtRefusals.Refuse(SdtIssueCodes.UnknownSuffix, SdtIssueCodes.UnknownSuffixMessage, lowest, Path, SdtIssueKind.Suffix, suffix.Span)
                : SdtRefusals.Refuse(SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, lowest, Path);
        }
    }

    /// <summary>Returns the own part <paramref name="key"/> (<c>""</c> or <c>|x</c>), or <see langword="null"/> when absent.</summary>
    public SdtStagedField? Field(string key) => _own.GetValueOrDefault(key);

    /// <summary>
    /// Returns the input below single segment <paramref name="key"/> (as spelled), located at RM attribute
    /// <paramref name="attribute"/>, or <see langword="null"/> when absent. <paramref name="levels"/> counts the RM objects
    /// from this value to that one (two for a reference range's bound, which sits in its <c>range</c>).
    /// </summary>
    public SdtValueInput? Child(string key, string attribute, int levels = 1)
    {
        if (!_childByKey.TryGetValue((key, -1), out SdtValueInput? child))
        {
            return null;
        }

        child.Locate(this, attribute, null, levels);
        return child;
    }

    /// <summary>
    /// Returns the inputs below repeated segment <paramref name="key"/> in index order, located at list attribute
    /// <paramref name="attribute"/>; the indices must be exactly 0 to the highest (<c>cardinality</c>).
    /// </summary>
    public IReadOnlyList<SdtValueInput> Children(string key, string attribute, SdtLedger ledger)
    {
        ledger.ChargeWork(_children.Count);
        int count = 0;
        Entry? highest = null;
        foreach (Entry child in _children)
        {
            if (child.Key == key)
            {
                count++;
                highest = highest is null || child.Index > highest.Index ? child : highest;
            }
        }

        if (highest is null)
        {
            return [];
        }

        int top = highest.Index ?? 0;
        if (count != top + 1)
        {
            var path = new StringBuilder(Path == SdtIssueCodes.RootPath ? string.Empty : Path);
            SdtRmPath.Append(path, attribute, top);
            throw SdtRefusals.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, highest.Step?.Ordinal, path.ToString(), SdtIssueKind.Index, highest.Step?.IndexSpan);
        }

        var placed = new SdtValueInput[count];
        foreach (Entry child in _children)
        {
            if (child.Key == key)
            {
                int index = child.Index ?? 0;
                child.Input.Locate(this, attribute, index, levels: 2);
                placed[index] = child.Input;
            }
        }

        return placed;
    }

    /// <summary>A refusal of a value that lacks a part its descriptor requires (<c>missing-required</c>).</summary>
    public SdtRefusalException Missing() => Refuse(SdtIssueCodes.MissingRequired, SdtIssueCodes.MissingRequiredMessage, Ordinal);

    /// <summary>
    /// Returns the own fields of the indexed suffixes <paramref name="names"/> (<c>identifiers_id</c>, without <c>|</c>)
    /// as one index group, such as the identifiers of an inlined performer: the number of indices, which must be exactly
    /// 0 to the highest (<c>cardinality</c> at <paramref name="attribute"/>'s highest position otherwise).
    /// </summary>
    public int IndexedCount(IReadOnlySet<string> names, string attribute, SdtLedger ledger)
    {
        ledger.ChargeWork(_own.Count);
        var seen = new HashSet<int>();
        (int Index, SdtStagedField Field, Ast.FlatSuffix Suffix)? highest = null;
        foreach (SdtStagedField field in _own.Values)
        {
            if (!field.Address.IsRaw && field.Address.Suffixes is [{ Index: { } index } suffix] && names.Contains(suffix.Name))
            {
                seen.Add(index);
                highest = highest is { } top && top.Index >= index ? top : (index, field, suffix);
            }
        }

        if (highest is not { } last)
        {
            return 0;
        }

        if (seen.Count != last.Index + 1)
        {
            var path = new StringBuilder(Path == SdtIssueCodes.RootPath ? string.Empty : Path);
            SdtRmPath.Append(path, attribute, last.Index);
            throw SdtRefusals.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, last.Field.Ordinal, path.ToString(), SdtIssueKind.Index, last.Suffix.IndexSpan);
        }

        return seen.Count;
    }

    /// <summary>A refusal of a part whose JSON value is not valid for it (<c>invalid-value</c>); the value is never repeated.</summary>
    public SdtRefusalException Invalid(SdtStagedField field) => Refuse(SdtIssueCodes.InvalidValue, SdtIssueCodes.InvalidValueMessage, field.Ordinal);

    /// <summary>A refusal of a value whose code, terminology or display cannot be determined (<c>unresolved-term</c>).</summary>
    public SdtRefusalException Unresolved() => Refuse(SdtIssueCodes.UnresolvedTerm, SdtIssueCodes.UnresolvedTermMessage, Ordinal);

    /// <summary>A refusal of parts that cannot all hold (<c>conflict</c>).</summary>
    public SdtRefusalException Conflict(int ordinal) => Refuse(SdtIssueCodes.Conflict, SdtIssueCodes.ConflictMessage, ordinal);

    /// <summary>A refusal of a fragment whose type does not conform to the slot (<c>wrong-type</c>).</summary>
    public SdtRefusalException WrongType(int ordinal) => Refuse(SdtIssueCodes.WrongType, SdtIssueCodes.WrongTypeMessage, ordinal);

    private SdtRefusalException Refuse(string code, string message, int ordinal) =>
        SdtRefusals.Refuse(code, message, ordinal < 0 ? null : ordinal, Path);

    /// <summary>The own key of a field: <c>|raw</c>, or its suffixes as spelled, <c>""</c> for none; an unexpected attribute keeps its full key.</summary>
    private static string OwnKey(SdtFieldAddress address, bool attributeOwned, SdtLedger ledger, int ordinal)
    {
        if (address.IsRaw)
        {
            return RawKey;
        }

        if (address.Attribute is not null && !attributeOwned)
        {
            return address.Key;
        }

        var key = new StringBuilder();
        foreach (Ast.FlatSuffix suffix in address.Suffixes)
        {
            key.Append('|').Append(suffix.Name);
            if (suffix.Index is { } index)
            {
                key.Append(':').Append(index.ToString(CultureInfo.InvariantCulture));
            }
        }

        ledger.ChargeWork(SdtLedger.ScanUnits(key.Length), ordinal);
        return key.ToString();
    }

    private void AddObject(SdtStagedObject staged, SdtLedger ledger)
    {
        foreach (SdtStagedField field in staged.Fields)
        {
            Add(field, attributeOwned: false, ledger);
        }

        foreach (SdtStagedObject bound in staged.Children)
        {
            ledger.ChargeWork(1);
            var nested = new SdtValueInput(Path, Depth, bound.Node, bound.Step?.Effective);
            nested.AddObject(bound, ledger);
            string key = bound.Step!.Attribute;
            _childByKey.Add((key, bound.Index ?? -1), nested);
            _children.Add(new Entry(key, bound.Index, nested, null));
            Ordinal = Math.Max(Ordinal, nested.Ordinal);
        }
    }

    /// <summary>Places <paramref name="field"/> at the level its sub-path reaches, creating the levels on the way.</summary>
    private void Add(SdtStagedField field, bool attributeOwned, SdtLedger ledger)
    {
        SdtFieldAddress address = field.Address;
        SdtValueInput target = this;
        for (int level = 0; ; level++)
        {
            ledger.ChargeWork(1, field.Ordinal);
            target.Ordinal = Math.Max(target.Ordinal, field.Ordinal);
            if (level == address.Tail.Length)
            {
                target._own.Add(OwnKey(address, attributeOwned, ledger, field.Ordinal), field);
                return;
            }

            SdtFieldStep step = address.Tail[level];
            string key = step.IsRmAttribute ? "_" + step.Name : step.Name;
            if (!target._childByKey.TryGetValue((key, step.Index ?? -1), out SdtValueInput? child))
            {
                child = new SdtValueInput(target.Path, target.Depth, null, null);
                target._childByKey.Add((key, step.Index ?? -1), child);
                target._children.Add(new Entry(key, step.Index, child, step));
            }

            target = child;
        }
    }

    private void Locate(SdtValueInput parent, string attribute, int? index, int levels)
    {
        var path = new StringBuilder(parent.Path == SdtIssueCodes.RootPath ? string.Empty : parent.Path);
        SdtRmPath.Append(path, attribute, index);
        Path = path.ToString();
        Depth = parent.Depth + levels;
    }

    /// <summary>One sub-path segment or bound node below this level; <see cref="Step"/> is <see langword="null"/> for a bound node.</summary>
    private sealed record Entry(string Key, int? Index, SdtValueInput Input, SdtFieldStep? Step);
}
