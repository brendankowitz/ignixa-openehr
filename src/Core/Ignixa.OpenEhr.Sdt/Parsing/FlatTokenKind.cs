// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>Token kinds of the FLAT field language. Kinds from <see cref="InvalidCharacter"/> on end tokenization.</summary>
internal enum FlatTokenKind
{
    /// <summary>No token: the kind of the empty token at the end of input.</summary>
    End,

    /// <summary>A run of name characters outside an index; the grammar decides which name production it is.</summary>
    Name,

    /// <summary><c>/</c>.</summary>
    Slash,

    /// <summary><c>|</c>.</summary>
    Pipe,

    /// <summary><c>:</c>.</summary>
    Colon,

    /// <summary>The run of name characters directly after <c>:</c>; well formed only when it is a canonical decimal.</summary>
    Decimal,

    /// <summary>A character that no token starts with, or text that is not well-formed UTF-16.</summary>
    InvalidCharacter,

    /// <summary>The <c>/</c> that would start a segment beyond <see cref="SdtFormatOptions.MaxSegments"/>.</summary>
    SegmentLimit,

    /// <summary>The <c>|</c> that would start a suffix beyond <see cref="SdtFormatOptions.MaxSuffixes"/>.</summary>
    SuffixLimit,

    /// <summary>
    /// The first <see cref="FlatKeyTokenizer.MaxNameUnits"/> code units of a longer run of name characters outside an
    /// index: a part over the identifier limit in every role. The grammar refuses it as it would the whole run.
    /// </summary>
    NameLimit,
}
