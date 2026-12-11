// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The one spelling in which the Application accepts a UUID that a client supplies as a uid or as the object id of a
/// version uid: the 36-character hyphenated <c>D</c> form, in either letter case. Every other spelling (the 32-digit
/// <c>N</c> form, braced, parenthesised, <c>X</c> and whitespace-padded text) is refused, so a uid has exactly one text
/// form up to letter case and cannot alias another spelling of the same object.
/// </summary>
internal static class UuidText
{
    /// <summary>
    /// Parses <paramref name="text"/> as a hyphenated UUID. <see cref="Guid.TryParseExact(string?, string?, out Guid)"/>
    /// also trims surrounding whitespace, so the length is checked first (the <c>D</c> form is always 36 characters).
    /// </summary>
    public static bool TryParse(string? text, out Guid uuid)
    {
        uuid = default;
        return text is { Length: 36 } && Guid.TryParseExact(text, "D", out uuid);
    }
}
