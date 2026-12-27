// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// The budget of one FLAT or STRUCTURED operation: work, staged nodes, text and keys, each debited before the work it
/// pays for and never credited back. Exhausting a counter refuses the operation with its limit code. Call-local and
/// not thread-safe; immutable <see cref="SdtContext"/> instances share it, so forking a context never restores credit.
/// </summary>
internal sealed class SdtLedger(SdtFormatOptions options)
{
    /// <summary>Gets the options whose limits this ledger enforces.</summary>
    public SdtFormatOptions Options { get; } = options;

    /// <summary>Gets the work units spent.</summary>
    public long Work { get; private set; }

    /// <summary>Gets the staged occurrences and RM objects created.</summary>
    public int Nodes { get; private set; }

    /// <summary>Gets the UTF-16 code units of decoded, copied and generated text.</summary>
    public long Text { get; private set; }

    /// <summary>Gets the physical property visits.</summary>
    public int Keys { get; private set; }

    /// <summary>Gets the logical leaf fields.</summary>
    public int Leaves { get; private set; }

    /// <summary>
    /// The extra units of scanning, hashing, comparing or copying <paramref name="length"/> code units or bytes:
    /// one per started KiB.
    /// </summary>
    public static long ScanUnits(long length) => (length + 1023) / 1024;

    /// <summary>Debits <paramref name="units"/> work units (<c>work-limit</c>).</summary>
    public void ChargeWork(long units, int? ordinal = null)
    {
        if (units > Options.MaxWorkUnits - Work)
        {
            throw Exceeded(SdtIssueCodes.WorkLimit, ordinal);
        }

        Work += units;
    }

    /// <summary>
    /// Debits the work of hashing or comparing <paramref name="key"/> in a lookup whose own unit the caller charges: one
    /// unit per whole KiB, so with the lookup's unit every started KiB is paid, and a key under 1 KiB adds nothing. The
    /// same request text (the composition language, a context short form) can be looked up once per occurrence or per
    /// listed item, and neither it nor template text has a length bound of its own short of the value limits.
    /// </summary>
    public void ChargeKey(string key) => ChargeWork(key.Length / 1024);

    /// <summary>Debits <paramref name="length"/> code units of text (<c>text-limit</c>) and the work of scanning them.</summary>
    public void ChargeText(long length, int? ordinal = null)
    {
        if (length > Options.MaxTextCharacters - Text)
        {
            throw Exceeded(SdtIssueCodes.TextLimit, ordinal);
        }

        ChargeWork(ScanUnits(length), ordinal);
        Text += length;
    }

    /// <summary>Debits one staged occurrence or RM object (<c>node-limit</c>) and its work unit.</summary>
    public void ChargeNode(int? ordinal = null)
    {
        if (Nodes == Options.MaxNodes)
        {
            throw Exceeded(SdtIssueCodes.NodeLimit, ordinal);
        }

        ChargeWork(1, ordinal);
        Nodes++;
    }

    /// <summary>Debits <paramref name="count"/> property visits (<c>key-limit</c>) before any of them is read.</summary>
    public void ChargeKeys(int count, int? ordinal = null)
    {
        if (count > Options.MaxKeys - Keys)
        {
            throw Exceeded(SdtIssueCodes.KeyLimit, ordinal);
        }

        ChargeWork(count, ordinal);
        Keys += count;
    }

    /// <summary>Debits one logical leaf field (<c>key-limit</c>).</summary>
    public void ChargeLeaf(int ordinal)
    {
        if (Leaves == Options.MaxKeys)
        {
            throw Exceeded(SdtIssueCodes.KeyLimit, ordinal);
        }

        Leaves++;
    }

    /// <summary>A refusal for exceeding the limit <paramref name="code"/>, at the document root.</summary>
    public static SdtRefusalException Exceeded(string code, int? ordinal, SdtSpan? span = null) =>
        new(new SdtIssue(SdtIssueCodes.RootPath, code, SdtIssueCodes.LimitMessage, SdtIssueSeverity.Error, SdtIssueKind.Limit, span, ordinal));
}
