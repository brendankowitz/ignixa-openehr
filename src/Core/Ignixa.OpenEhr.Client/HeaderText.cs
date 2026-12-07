// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>Character rules for values the client places in HTTP header fields, which must never carry CR, LF or non-ASCII text.</summary>
internal static class HeaderText
{
    /// <summary>Non-empty and only printable ASCII (0x20-0x7E): safe inside a quoted header parameter once quotes and backslashes are escaped.</summary>
    public static bool IsPrintable(string value) => value.Length > 0 && value.All(c => c is >= ' ' and <= '~');

    /// <summary>Non-empty and only visible ASCII (0x21-0x7E): a single header token with no whitespace.</summary>
    public static bool IsVisible(string value) => value.Length > 0 && value.All(c => c is > ' ' and <= '~');

    /// <summary>Renders <paramref name="value"/> as an HTTP quoted-string.</summary>
    public static string Quote(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
