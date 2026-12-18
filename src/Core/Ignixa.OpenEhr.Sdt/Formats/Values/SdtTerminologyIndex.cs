// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The caller's <see cref="SdtFormatOptions.TerminologyRows"/>, indexed once per operation by
/// (group, language, code) and by (group, language, display). The rows are bounded by
/// <see cref="SdtFormatOptions.MaxArrayLength"/> (<c>array-limit</c>) and charged before they are indexed. Two different
/// rows under one key identify neither: the lookup reports the key as unknown, so an ambiguous short form is
/// <c>unresolved-term</c> where it is used, never a guess; an exact repeat of a row is the same term. No other
/// terminology is consulted. Call-local; not thread-safe.
/// </summary>
internal sealed class SdtTerminologyIndex
{
    private readonly Dictionary<(string Group, string Language, string Code), SdtTerminologyRow?> _byCode = [];
    private readonly Dictionary<(string Group, string Language, string Display), SdtTerminologyRow?> _byDisplay = [];

    private SdtTerminologyIndex()
    {
    }

    /// <summary>Indexes the rows of <paramref name="ledger"/>'s options, refusing more than the array limit before any work.</summary>
    public static SdtTerminologyIndex Create(SdtLedger ledger)
    {
        IReadOnlyList<SdtTerminologyRow> rows = ledger.Options.TerminologyRows;
        if (rows.Count > ledger.Options.MaxArrayLength)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.ArrayLimit, ordinal: null);
        }

        ledger.ChargeWork(rows.Count);
        var index = new SdtTerminologyIndex();
        foreach (SdtTerminologyRow row in rows)
        {
            ledger.ChargeWork(SdtLedger.ScanUnits((long)row.Group.Length + row.Language.Length + row.Code.Length + row.Display.Length));
            Add(index._byCode, (row.Group, row.Language, row.Code), row);
            Add(index._byDisplay, (row.Group, row.Language, row.Display), row);
        }

        return index;
    }

    /// <summary>Returns the one row of <paramref name="group"/> in <paramref name="language"/> with <paramref name="code"/>, if exactly one.</summary>
    public SdtTerminologyRow? ByCode(string group, string language, string code) => _byCode.GetValueOrDefault((group, language, code));

    /// <summary>Returns the one row of <paramref name="group"/> in <paramref name="language"/> displayed as <paramref name="display"/>, if exactly one.</summary>
    public SdtTerminologyRow? ByDisplay(string group, string language, string display) => _byDisplay.GetValueOrDefault((group, language, display));

    private static void Add<TKey>(Dictionary<TKey, SdtTerminologyRow?> index, TKey key, SdtTerminologyRow row)
        where TKey : notnull
    {
        index[key] = !index.TryGetValue(key, out SdtTerminologyRow? existing) || existing == row ? row : null;
    }
}
