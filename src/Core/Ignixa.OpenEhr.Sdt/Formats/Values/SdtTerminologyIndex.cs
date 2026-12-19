// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The caller's <see cref="SdtFormatOptions.TerminologyRows"/>, indexed by (group, language, code) and by (group,
/// language, display) on the first lookup. One instance serves a whole operation: context resolution creates it and
/// hands it on as <c>SdtContextPlan.Terminology</c>, and every later scope of the operation (slice 5's materializer
/// reading explicit fields) must share that instance rather than index the rows again. The rows are bounded by
/// <see cref="SdtFormatOptions.MaxArrayLength"/> (<c>array-limit</c>) and charged once, before they are indexed; each
/// lookup is charged one unit and the scan of its key. Two different rows under one key identify neither: the lookup
/// reports the key as unknown, so an ambiguous short form is <c>unresolved-term</c> where it is used, never a guess; an
/// exact repeat of a row is the same term. No other terminology is consulted. Call-local; not thread-safe.
/// </summary>
/// <param name="ledger">The operation's budget, which also supplies the rows.</param>
internal sealed class SdtTerminologyIndex(SdtLedger ledger)
{
    private readonly Dictionary<(string Group, string Language, string Code), SdtTerminologyRow?> _byCode = [];
    private readonly Dictionary<(string Group, string Language, string Display), SdtTerminologyRow?> _byDisplay = [];
    private bool _built;

    /// <summary>Returns the one row of <paramref name="group"/> in <paramref name="language"/> with <paramref name="code"/>, if exactly one.</summary>
    public SdtTerminologyRow? ByCode(string group, string language, string code)
    {
        Prepare(group, language, code);
        return _byCode.GetValueOrDefault((group, language, code));
    }

    /// <summary>Returns the one row of <paramref name="group"/> in <paramref name="language"/> displayed as <paramref name="display"/>, if exactly one.</summary>
    public SdtTerminologyRow? ByDisplay(string group, string language, string display)
    {
        Prepare(group, language, display);
        return _byDisplay.GetValueOrDefault((group, language, display));
    }

    private static void Add<TKey>(Dictionary<TKey, SdtTerminologyRow?> index, TKey key, SdtTerminologyRow row)
        where TKey : notnull
    {
        index[key] = !index.TryGetValue(key, out SdtTerminologyRow? existing) || existing == row ? row : null;
    }

    /// <summary>Indexes the rows on first use, refusing more than the array limit before any work, then charges this lookup.</summary>
    private void Prepare(string group, string language, string key)
    {
        if (!_built)
        {
            IReadOnlyList<SdtTerminologyRow> rows = ledger.Options.TerminologyRows;
            if (rows.Count > ledger.Options.MaxArrayLength)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.ArrayLimit, ordinal: null);
            }

            ledger.ChargeWork(rows.Count);
            foreach (SdtTerminologyRow row in rows)
            {
                ledger.ChargeWork(SdtLedger.ScanUnits((long)row.Group.Length + row.Language.Length + row.Code.Length + row.Display.Length));
                Add(_byCode, (row.Group, row.Language, row.Code), row);
                Add(_byDisplay, (row.Group, row.Language, row.Display), row);
            }

            _built = true;
        }

        ledger.ChargeWork(1 + SdtLedger.ScanUnits((long)group.Length + language.Length + key.Length));
    }
}