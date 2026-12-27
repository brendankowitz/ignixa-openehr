// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// The width of a simplified-format identifier: a key segment or suffix (without its <c>_</c> marker or index), a code,
/// a terminology id, a language, a territory, a fragment's <c>_type</c>, an archetype id or a node id. It is the OPT
/// parser's ceiling (<see cref="ConstraintReader.MaxIdentifierLength"/>), so the same identifier gets one answer
/// wherever it is written, and every later lookup, comparison or hash of one is a small constant cost. A local resource
/// policy, not a standards rule; free text is not bounded by it.
/// </summary>
internal static class SdtIdentifiers
{
    /// <summary>The longest identifier, in UTF-16 code units.</summary>
    public const int MaxLength = ConstraintReader.MaxIdentifierLength;

    /// <summary>
    /// The longest JSON string token that can decode to an identifier: its quotes and six bytes (<c>\uXXXX</c>) per code
    /// unit. A longer token is refused before it is decoded.
    /// </summary>
    public const int MaxTokenBytes = (6 * MaxLength) + 2;

    /// <summary>Refuses an identifier value longer than <see cref="MaxLength"/> (<c>value-limit</c>).</summary>
    public static void CheckValue(string? value, int? ordinal)
    {
        if (value is { Length: > MaxLength })
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.ValueLimit, ordinal);
        }
    }

    /// <summary>
    /// Refuses a key segment, suffix or root of <paramref name="length"/> code units, its marker and index excluded, longer
    /// than <see cref="MaxLength"/> (<c>key-length-limit</c>): what a reader would refuse is not written.
    /// </summary>
    public static void CheckKeyPart(int length)
    {
        if (length > MaxLength)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.KeyLengthLimit, ordinal: null);
        }
    }
}
