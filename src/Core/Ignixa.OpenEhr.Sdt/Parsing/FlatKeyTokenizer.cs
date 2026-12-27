// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Superpower;
using Superpower.Model;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>
/// Superpower tokenizer for the FLAT field language. It reads each Unicode scalar once and never fails: a character
/// that starts no token, text that is not well-formed UTF-16, a separator past the segment or suffix limit, or a run of
/// name characters outside an index that reaches <see cref="MaxNameUnits"/> becomes one terminal invalid token and
/// tokenizing stops there, so no token is built, and nothing is read, beyond a limit. Tokenizing also stops
/// after a <c>:</c> that follows a <c>:</c> or an index, which the grammar always refuses.
/// <para>
/// Segments are counted from 1 (the root or <c>ctx</c>); each <c>/</c> before the first <c>|</c> starts another.
/// Each <c>|</c> starts a suffix. A <c>/</c> after a <c>|</c> is left to the grammar, which refuses it.
/// </para>
/// One instance tokenizes one key; it is not thread-safe.
/// </summary>
internal sealed class FlatKeyTokenizer(int maxSegments, int maxSuffixes) : Tokenizer<FlatTokenKind>
{
    /// <summary>
    /// The most code units of a name run read: enough to prove a part over <see cref="SdtIdentifiers.MaxLength"/> in
    /// every role, its <c>_</c> marker excluded. An index's digits are not a part and are read in full.
    /// </summary>
    public const int MaxNameUnits = SdtIdentifiers.MaxLength + 2;

    /// <summary>Gets one unit per scalar read and per token produced.</summary>
    public long WorkUnits { get; private set; }

    /// <summary>True for the kinds that end tokenization because the text is malformed or over a limit.</summary>
    public static bool IsInvalid(FlatTokenKind kind) => kind >= FlatTokenKind.InvalidCharacter;

    protected override IEnumerable<Result<FlatTokenKind>> Tokenize(TextSpan span)
    {
        string text = span.Source!;
        int offset = 0;
        int segments = 1;
        int suffixes = 0;
        FlatTokenKind previous = FlatTokenKind.End;
        while (offset < text.Length)
        {
            int start = offset;
            FlatTokenKind kind;
            switch (text[offset])
            {
                case '/':
                    offset++;
                    kind = suffixes > 0 ? FlatTokenKind.Slash : Count(ref segments, maxSegments, FlatTokenKind.Slash, FlatTokenKind.SegmentLimit);
                    break;
                case '|':
                    offset++;
                    kind = Count(ref suffixes, maxSuffixes, FlatTokenKind.Pipe, FlatTokenKind.SuffixLimit);
                    break;
                case ':':
                    offset++;
                    kind = FlatTokenKind.Colon;
                    break;
                default:
                    bool index = previous == FlatTokenKind.Colon;
                    offset = ScanName(text, offset, index ? int.MaxValue : MaxNameUnits);
                    if (offset > start)
                    {
                        kind = index ? FlatTokenKind.Decimal
                            : offset - start >= MaxNameUnits ? FlatTokenKind.NameLimit
                            : FlatTokenKind.Name;
                    }
                    else
                    {
                        offset += Rune.DecodeFromUtf16(text.AsSpan(offset), out _, out int consumed) == OperationStatus.Done ? consumed : 1;
                        kind = FlatTokenKind.InvalidCharacter;
                    }

                    break;
            }

            WorkUnits++;
            yield return Result.Value(kind, Here(text, start), Here(text, offset));

            // A ':' straight after a ':' or an index is the grammar's refusal, wherever it sits, so nothing past it is read.
            if (IsInvalid(kind) || (kind == FlatTokenKind.Colon && previous is FlatTokenKind.Colon or FlatTokenKind.Decimal))
            {
                yield break;
            }

            previous = kind;
        }
    }

    // Absolute offsets are all the grammar reads; line 1 and a column that tracks the offset keep Superpower consistent.
    private static TextSpan Here(string text, int offset) => new(text, new Position(offset, 1, offset + 1), text.Length - offset);

    private static FlatTokenKind Count(ref int count, int limit, FlatTokenKind separator, FlatTokenKind overLimit)
    {
        if (count == limit)
        {
            return overLimit;
        }

        count++;
        return separator;
    }

    /// <summary>
    /// Returns the offset after the run of name scalars at <paramref name="offset"/>, or after its first whole scalars
    /// that reach <paramref name="maxUnits"/> code units.
    /// </summary>
    private int ScanName(string text, int offset, int maxUnits)
    {
        int start = offset;
        ReadOnlySpan<char> rest = text.AsSpan(offset);
        while (offset - start < maxUnits
            && Rune.DecodeFromUtf16(rest, out Rune rune, out int consumed) == OperationStatus.Done && FlatKeySyntax.IsNameRune(rune))
        {
            WorkUnits++;
            offset += consumed;
            rest = rest[consumed..];
        }

        return offset;
    }
}
