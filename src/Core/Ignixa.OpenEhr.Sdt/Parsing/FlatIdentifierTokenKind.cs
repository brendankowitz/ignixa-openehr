// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>Token kinds of a compact identifier list. Kinds from <see cref="StrayColon"/> on end tokenization.</summary>
internal enum FlatIdentifierTokenKind
{
    /// <summary>No token: the kind of the empty token at the end of input.</summary>
    End,

    /// <summary>A non-empty component: a run of well-formed text without <c>:</c> or <c>;</c>.</summary>
    Text,

    /// <summary><c>::</c> between the components of a row.</summary>
    Separator,

    /// <summary><c>;</c> between rows.</summary>
    RowSeparator,

    /// <summary>A <c>:</c> that is not part of <c>::</c>; components cannot hold one.</summary>
    StrayColon,

    /// <summary>
    /// A token the row grammar cannot accept at its position: a <c>::</c> after the third or with no id before it, or a
    /// <c>;</c> before the third <c>::</c>.
    /// </summary>
    Misplaced,

    /// <summary>Text that is not well-formed UTF-16.</summary>
    InvalidCharacter,

    /// <summary>The <c>;</c> that would start a row beyond <see cref="SdtFormatOptions.MaxArrayLength"/>.</summary>
    RowLimit,
}
