// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using Superpower;
using Superpower.Model;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>
/// Superpower tokenizer for a compact identifier list. It reads each Unicode scalar once and never fails: a lone
/// <c>:</c>, text that is not well-formed UTF-16, or a <c>;</c> past the row limit becomes one terminal invalid token and
/// tokenizing stops there, so no token is built beyond the limit. One instance tokenizes one text; it is not thread-safe.
/// </summary>
internal sealed class FlatIdentifierTokenizer(int maxRows) : Tokenizer<FlatIdentifierTokenKind>
{
    /// <summary>Gets one unit per scalar read and per token produced.</summary>
    public long WorkUnits { get; private set; }

    /// <summary>True for the kinds that end tokenization because the text is malformed or over a limit.</summary>
    public static bool IsInvalid(FlatIdentifierTokenKind kind) => kind >= FlatIdentifierTokenKind.StrayColon;

    protected override IEnumerable<Result<FlatIdentifierTokenKind>> Tokenize(TextSpan span)
    {
        string text = span.Source!;
        int offset = 0;
        int rows = 1;
        while (offset < text.Length)
        {
            int start = offset;
            FlatIdentifierTokenKind kind;
            switch (text[offset])
            {
                case FlatIdentifierSyntax.Colon:
                    bool pair = offset + 1 < text.Length && text[offset + 1] == FlatIdentifierSyntax.Colon;
                    offset += pair ? 2 : 1;
                    kind = pair ? FlatIdentifierTokenKind.Separator : FlatIdentifierTokenKind.StrayColon;
                    break;
                case FlatIdentifierSyntax.RowSeparator:
                    offset++;
                    kind = rows == maxRows ? FlatIdentifierTokenKind.RowLimit : FlatIdentifierTokenKind.RowSeparator;
                    rows++;
                    break;
                default:
                    offset = ScanText(text, offset);
                    if (offset > start)
                    {
                        kind = FlatIdentifierTokenKind.Text;
                    }
                    else
                    {
                        offset++;
                        kind = FlatIdentifierTokenKind.InvalidCharacter;
                    }

                    break;
            }

            WorkUnits++;
            yield return Result.Value(kind, Here(text, start), Here(text, offset));
            if (IsInvalid(kind))
            {
                yield break;
            }
        }
    }

    private static TextSpan Here(string text, int offset) => new(text, new Position(offset, 1, offset + 1), text.Length - offset);

    /// <summary>Returns the offset after the run of well-formed scalars other than the delimiters at <paramref name="offset"/>.</summary>
    private int ScanText(string text, int offset)
    {
        ReadOnlySpan<char> rest = text.AsSpan(offset);
        while (Rune.DecodeFromUtf16(rest, out Rune rune, out int consumed) == OperationStatus.Done
            && rune.Value is not (FlatIdentifierSyntax.Colon or FlatIdentifierSyntax.RowSeparator))
        {
            WorkUnits++;
            offset += consumed;
            rest = rest[consumed..];
        }

        return offset;
    }
}
