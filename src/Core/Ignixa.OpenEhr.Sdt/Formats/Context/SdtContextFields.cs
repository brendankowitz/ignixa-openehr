// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// The staged <c>ctx/</c> fields of one document by family and index, with the inputs the descriptors read them from,
/// and which families had a target: a family supplied without any is reported <c>context-unused</c> once resolution
/// ends. Refusals point at <c>/</c> and the field's property visit, never repeating the value. Call-local.
/// </summary>
internal sealed class SdtContextFields
{
    private const int Unindexed = -1;

    private static readonly SdtValueShape Bare = new([SdtValueShape.Bare], []);

    private readonly Dictionary<string, SortedDictionary<int, List<SdtStagedContextField>>> _families = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _lowest = new(StringComparer.Ordinal);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private readonly SdtLedger _ledger;

    public SdtContextFields(ImmutableArray<SdtStagedContextField> fields, SdtLedger ledger)
    {
        _ledger = ledger;
        ledger.ChargeWork(fields.Length);
        foreach (SdtStagedContextField field in fields)
        {
            SortedDictionary<int, List<SdtStagedContextField>> indices = _families.TryGetValue(field.Name, out var known) ? known : _families[field.Name] = [];
            (indices.TryGetValue(field.Index ?? Unindexed, out var members) ? members : indices[field.Index ?? Unindexed] = []).Add(field);
            _lowest[field.Name] = _lowest.TryGetValue(field.Name, out int lowest) ? Math.Min(lowest, field.Ordinal) : field.Ordinal;
        }
    }

    /// <summary>Returns whether family <paramref name="name"/> was supplied.</summary>
    public bool Has(string name) => _families.ContainsKey(name);

    /// <summary>
    /// Returns the lowest property visit of family <paramref name="name"/>, or <see langword="null"/> when it was not
    /// supplied: one charged lookup, as every shadowed slot of every locatable asks for it.
    /// </summary>
    public int? Ordinal(string name)
    {
        _ledger.ChargeWork(1);
        return _lowest.TryGetValue(name, out int lowest) ? lowest : null;
    }

    /// <summary>Returns the indices any of <paramref name="names"/> was supplied at, ascending (staging checked they are dense).</summary>
    public IReadOnlyList<int> Indices(params string[] names) =>
        [.. names.Where(_families.ContainsKey).SelectMany(name => _families[name].Keys).Distinct().Order()];

    /// <summary>Returns the fields of family <paramref name="name"/> at <paramref name="index"/> (unindexed by default).</summary>
    public IReadOnlyList<SdtStagedContextField> Fields(string name, int index = Unindexed) =>
        _families.TryGetValue(name, out var indices) && indices.TryGetValue(index, out var fields) ? fields : [];

    /// <summary>Returns the input of family <paramref name="name"/> at <paramref name="index"/>, or <see langword="null"/> when it was not supplied.</summary>
    public SdtValueInput? Input(string name, int index = Unindexed) =>
        Fields(name, index) is { Count: > 0 } fields ? SdtValueInput.FromContext(fields, SdtIssueCodes.RootPath, _ledger) : null;

    /// <summary>Returns the string of a family that takes a bare value only, or <see langword="null"/> when it was not supplied.</summary>
    public string? Text(string name, SdtValueScope scope, int index = Unindexed)
    {
        if (Input(name, index) is not { } input)
        {
            return null;
        }

        input.Expect(Bare);
        return SdtScalars.String(input, SdtValueShape.Bare, scope) ?? throw input.Missing();
    }

    /// <summary>
    /// Returns the identifier of a family that takes a bare value only (<c>ctx/language</c>, <c>ctx/territory</c>), or
    /// <see langword="null"/> when it was not supplied; one past the identifier limit is refused (<c>value-limit</c>), whether
    /// or not an explicit field later overrides it.
    /// </summary>
    public string? Identifier(string name, SdtValueScope scope)
    {
        if (Input(name) is not { } input)
        {
            return null;
        }

        input.Expect(Bare);
        return SdtScalars.Identifier(input, SdtValueShape.Bare, scope) ?? throw input.Missing();
    }

    /// <summary>Returns the boolean of a family that takes a bare value only, or <see langword="null"/> when it was not supplied.</summary>
    public bool? Flag(string name, SdtValueScope scope)
    {
        if (Input(name) is not { } input)
        {
            return null;
        }

        input.Expect(Bare);
        return SdtScalars.Boolean(input, SdtValueShape.Bare, scope) ?? throw input.Missing();
    }

    /// <summary>Returns the date-time text of a family, checked with the RM's ISO 8601 reader (<c>invalid-value</c>).</summary>
    public string? DateTime(string name, SdtValueScope scope)
    {
        if (Text(name, scope) is not { } text)
        {
            return null;
        }

        _ledger.ChargeWork(1 + SdtLedger.ScanUnits(text.Length));
        return Rm.Iso8601DateTime.TryParse(text, out _)
            ? text
            : throw SdtRefusals.Refuse(SdtIssueCodes.InvalidValue, SdtIssueCodes.InvalidValueMessage, Ordinal(name), SdtIssueCodes.RootPath);
    }

    /// <summary>Records that <paramref name="names"/> had a target, applied or shadowed.</summary>
    public void Use(params string[] names)
    {
        foreach (string name in names)
        {
            _used.Add(name);
        }
    }

    /// <summary>Returns the supplied families that had no target, with their lowest property visit, in visit order.</summary>
    public IEnumerable<(string Name, int Ordinal)> Unused() =>
        _families.Keys.Where(name => !_used.Contains(name)).Select(name => (name, Ordinal(name)!.Value)).OrderBy(family => family.Item2);
}
