// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>
/// Character classes and name productions of the FLAT field language (design section 2):
/// <code>
/// word    = lower { lower | digit | "_" } ;
/// id      = initial { initial | digit | "_" } ;
/// initial = alphabetic | "." | "-" ;   alphabetic = Lu | Ll | Lt | Lm | Lo | Nl | Mn | Mc
/// </code>
/// Classification is by Unicode scalar and general category, never by culture. Text that is not well-formed UTF-16
/// matches no production.
/// </summary>
internal static class FlatKeySyntax
{
    /// <summary>The reserved first segment of a context key.</summary>
    public const string ContextPrefix = "ctx";

    /// <summary>The one suffix that starts with <see cref="RmAttributeMarker"/>: the party type discriminator.</summary>
    public const string TypeSuffix = "_type";

    /// <summary>Marks a segment as an RM attribute name rather than a web template id.</summary>
    public const char RmAttributeMarker = '_';

    private static readonly SearchValues<char> WordCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789_");

    /// <summary>True for a scalar that can appear in a name: the union of every name production's characters.</summary>
    public static bool IsNameRune(Rune rune) => rune.Value is '_' or (>= '0' and <= '9') || IsInitial(rune);

    /// <summary>True when <paramref name="text"/> is an <c>id</c>: a web template node id spelled as supplied.</summary>
    public static bool IsId(ReadOnlySpan<char> text)
    {
        bool first = true;
        while (!text.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(text, out Rune rune, out int consumed) != OperationStatus.Done
                || !(IsInitial(rune) || (!first && rune.Value is '_' or (>= '0' and <= '9'))))
            {
                return false;
            }

            first = false;
            text = text[consumed..];
        }

        return !first;
    }

    /// <summary>True when <paramref name="text"/> is a <c>word</c>: lowercase ASCII, digits and <c>_</c>, starting with a letter.</summary>
    public static bool IsWord(ReadOnlySpan<char> text) =>
        !text.IsEmpty && char.IsAsciiLetterLower(text[0]) && !text.ContainsAnyExcept(WordCharacters);

    /// <summary>True when <paramref name="text"/> is a suffix name: a <c>word</c> or <c>_type</c>.</summary>
    public static bool IsSuffixName(ReadOnlySpan<char> text) => IsWord(text) || text.SequenceEqual(TypeSuffix);

    private static bool IsInitial(Rune rune) =>
        rune.Value is '.' or '-'
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
}
