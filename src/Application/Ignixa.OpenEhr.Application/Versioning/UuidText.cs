// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The one spelling in which the Application accepts a UUID that a client supplies as a uid or as the object id of a
/// version uid: the 36-character hyphenated <c>D</c> form, in either letter case. Every other spelling (the 32-digit
/// <c>N</c> form, braced, parenthesised, <c>X</c> and whitespace-padded text) is refused, so a uid has exactly one text
/// form up to letter case and cannot alias another spelling of the same object. The layout is checked here because
/// <see cref="Guid.TryParseExact(ReadOnlySpan{char}, string?, out Guid)"/> is lenient inside a group: it accepts a
/// <c>0x</c>/<c>0X</c> prefix or a <c>+</c> sign in place of leading zeros.
/// </summary>
internal static class UuidText
{
    /// <summary>Parses <paramref name="text"/> as a hyphenated UUID, which <see cref="IsDLayout"/> must accept first.</summary>
    public static bool TryParse(string? text, out Guid uuid)
    {
        uuid = default;
        return text is not null && IsDLayout(text) && Guid.TryParseExact(text, "D", out uuid);
    }

    /// <summary>Gets whether <paramref name="text"/> is 36 characters: ASCII hex digits with a hyphen after the 8th, 12th, 16th and 20th.</summary>
    public static bool IsDLayout(ReadOnlySpan<char> text)
    {
        if (text.Length != 36)
        {
            return false;
        }

        for (int i = 0; i < text.Length; i++)
        {
            bool hyphen = i is 8 or 13 or 18 or 23;
            if (hyphen ? text[i] != '-' : !char.IsAsciiHexDigit(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Gets whether <paramref name="text"/> is exactly 32 ASCII hex digits.</summary>
    public static bool IsNLayout(ReadOnlySpan<char> text)
    {
        if (text.Length != 32)
        {
            return false;
        }

        foreach (char c in text)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
