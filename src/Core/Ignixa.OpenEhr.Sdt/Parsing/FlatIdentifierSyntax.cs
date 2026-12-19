// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>
/// The compact identifier list of <c>ctx/participation_identifiers</c> (design section 5):
/// <code>
/// list = row { ";" row } EOF ;
/// row  = component "::" component "::" requiredId "::" component ;   (issuer, assigner, id, type)
/// </code>
/// A component is any well-formed text without <c>:</c> or <c>;</c>; there is no escaping. An empty optional component
/// means the part is absent.
/// </summary>
internal static class FlatIdentifierSyntax
{
    public const char Colon = ':';
    public const char RowSeparator = ';';

    private static readonly SearchValues<char> Delimiters = SearchValues.Create(":;");

    /// <summary>True when <paramref name="text"/> is a non-empty component: well-formed UTF-16 without a delimiter.</summary>
    public static bool IsComponent(ReadOnlySpan<char> text) => !text.IsEmpty && !text.ContainsAny(Delimiters) && IsWellFormed(text);

    private static bool IsWellFormed(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(text, out _, out int consumed) != OperationStatus.Done)
            {
                return false;
            }

            text = text[consumed..];
        }

        return true;
    }
}
