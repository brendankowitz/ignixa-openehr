// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.InteropServices;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The call-local scope the value descriptors read and write in: the operation's budget, the language whose labels
/// an omitted display is derived from, and the warnings a read produced (for the caller to coalesce). Not thread-safe;
/// it lives for one operation.
/// </summary>
/// <param name="ledger">The operation's budget.</param>
/// <param name="language">
/// The language of the derived labels, an ISO 639-1 code; <see langword="null"/> for the template's default language.
/// </param>
internal sealed class SdtValueScope(SdtLedger ledger, string? language = null)
{
    private readonly List<SdtIssue> _warnings = [];
    private readonly Dictionary<object, object> _indexes = new(ReferenceEqualityComparer.Instance);

    public SdtLedger Ledger { get; } = ledger;

    public string? Language { get; } = language;

    public SdtFormatOptions Options => Ledger.Options;

    /// <summary>
    /// Gets the namespace and scheme <c>ctx/id_namespace</c> and <c>ctx/id_scheme</c> supply to an external reference
    /// read with an id but without its own; empty on write, which never relies on context.
    /// </summary>
    public SdtReferenceDefaults References { get; init; } = SdtReferenceDefaults.None;

    /// <summary>
    /// Gets the caller's terminology rows, indexed and charged on first use; a scope of an operation that already has an
    /// index (<c>SdtContextPlan.Terminology</c>) must be given it, so the rows are indexed once per operation.
    /// </summary>
    public SdtTerminologyIndex Terminology { get; init; } = new(ledger);

    /// <summary>Gets the warnings of the reads so far, in order.</summary>
    public IReadOnlyList<SdtIssue> Warnings => _warnings;

    /// <summary>Records a warning with the fixed <paramref name="message"/> of <paramref name="code"/>.</summary>
    public void Warn(string code, string message, string path, int? ordinal)
    {
        Ledger.ChargeWork(1, ordinal);
        _warnings.Add(new SdtIssue(path, code, message, SdtIssueSeverity.Warning, FieldOrdinal: ordinal));
    }

    /// <summary>
    /// Returns the item of <paramref name="items"/> of the template object <paramref name="owner"/> (a coded input, an
    /// ordinal constraint) whose <paramref name="key"/> is <paramref name="value"/>, or <see langword="null"/> when none or
    /// several are. The items are indexed once per call and charged once, so a term lookup per value is not a scan of the
    /// list; every item's key is indexed, used or not, and template text has no length bound of its own: each item costs
    /// one unit, and one more per whole KiB of its key, charged before the key is hashed (a key under 1 KiB adds nothing).
    /// Each lookup costs one unit, and one more per whole KiB of <paramref name="value"/>, charged before it is hashed: the
    /// same request text (a context short form) is looked up once per occurrence that takes it.
    /// </summary>
    public T? Find<T>(object owner, IReadOnlyList<T> items, Func<T, string> key, string value)
        where T : class
    {
        IReadOnlyDictionary<string, T?> index = Index(owner, items, key);
        Ledger.ChargeKey(value);
        return index.GetValueOrDefault(value);
    }

    /// <summary>
    /// Returns the entry of <paramref name="labels"/> (a listed value's or a node's localized texts) in <see cref="Language"/>,
    /// or <see langword="null"/> without a language or an entry. The language is charged as a key before it is hashed
    /// (<see cref="SdtLedger.ChargeKey"/>): it is request text up to the value limit, looked up once per listed item or
    /// occurrence; the caller pays the lookup's own unit.
    /// </summary>
    public string? Localized(IReadOnlyDictionary<string, string> labels)
    {
        if (Language is not { } language)
        {
            return null;
        }

        Ledger.ChargeKey(language);
        return labels.GetValueOrDefault(language);
    }

    private IReadOnlyDictionary<string, T?> Index<T>(object owner, IReadOnlyList<T> items, Func<T, string> key)
        where T : class
    {
        Ledger.ChargeWork(1);
        if (_indexes.TryGetValue(owner, out object? cached))
        {
            return (IReadOnlyDictionary<string, T?>)cached;
        }

        Ledger.ChargeWork(items.Count);
        var index = new Dictionary<string, T?>(items.Count, StringComparer.Ordinal);
        foreach (T item in items)
        {
            string itemKey = key(item);
            Ledger.ChargeKey(itemKey);
            ref T? entry = ref CollectionsMarshal.GetValueRefOrAddDefault(index, itemKey, out bool exists);
            entry = exists ? null : item;
        }

        _indexes.Add(owner, index);
        return index;
    }
}
