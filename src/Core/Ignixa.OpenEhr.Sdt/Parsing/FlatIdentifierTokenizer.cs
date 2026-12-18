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
/// <c>:</c>, text that is not well-formed UTF-16, a <c>;</c> past the row limit, or a token the row grammar must refuse
/// at its position becomes one terminal invalid token and tokenizing stops there, so no token is built beyond what the
/// grammar can accept. It follows the grammar's <c>component "::" component "::" id "::" component</c> row shape by
/// counting the separators of the current row, which is why one row never holds more than seven tokens.
/// Its work, one unit per scalar read and per token produced, is passed to <c>spend</c> before the scalar is consumed or
/// the token produced, so a spend that refuses stops tokenizing before the work it would pay for.
/// One instance tokenizes one text; it is not thread-safe.
/// </summary>
internal sealed class FlatIdentifierTokenizer(int maxRows, Action<long> spend) : Tokenizer<FlatIdentifierTokenKind>
{
    private const int SeparatorsPerRow = 3;

    /// <summary>True for the kinds that end tokenization because the text is malformed or over a limit.</summary>
    public static bool IsInvalid(FlatIdentifierTokenKind kind) => kind >= FlatIdentifierTokenKind.StrayColon;

    protected override IEnumerable<Result<FlatIdentifierTokenKind>> Tokenize(TextSpan span)
    {
        string text = span.Source!;
        int offset = 0;
        int rows = 1;
        int separators = 0;
        FlatIdentifierTokenKind previous = FlatIdentifierTokenKind.End;
        while (offset < text.Length)
        {
            int start = offset;
            FlatIdentifierTokenKind kind;
            switch (text[offset])
            {
                case FlatIdentifierSyntax.Colon:
                    bool pair = offset + 1 < text.Length && text[offset + 1] == FlatIdentifierSyntax.Colon;
                    offset += pair ? 2 : 1;
                    if (!pair)
                    {
                        kind = FlatIdentifierTokenKind.StrayColon;
                    }
                    else if (separators == SeparatorsPerRow || (separators == SeparatorsPerRow - 1 && previous != FlatIdentifierTokenKind.Text))
                    {
                        kind = FlatIdentifierTokenKind.Misplaced;
                    }
                    else
                    {
                        separators++;
                        kind = FlatIdentifierTokenKind.Separator;
                    }

                    break;
                case FlatIdentifierSyntax.RowSeparator:
                    offset++;
                    if (rows == maxRows)
                    {
                        kind = FlatIdentifierTokenKind.RowLimit;
                    }
                    else if (separators < SeparatorsPerRow)
                    {
                        kind = FlatIdentifierTokenKind.Misplaced;
                    }
                    else
                    {
                        kind = FlatIdentifierTokenKind.RowSeparator;
                        separators = 0;
                    }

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

            spend(1);
            yield return Result.Value(kind, Here(text, start), Here(text, offset));
            if (IsInvalid(kind))
            {
                yield break;
            }

            previous = kind;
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
            spend(1);
            offset += consumed;
            rest = rest[consumed..];
        }

        return offset;
    }
}
