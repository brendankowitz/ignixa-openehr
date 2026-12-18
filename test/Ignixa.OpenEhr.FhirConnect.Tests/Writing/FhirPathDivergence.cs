// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>How the candidate write-path parser's outcome for one input relates to the legacy parser's.</summary>
internal enum FhirPathDivergence
{
    /// <summary>Same refusal or steps, chunks and completed prefix.</summary>
    Identical,

    /// <summary>Both refuse after the same steps; an unpositioned or input-echoing legacy message gained a fixed, positioned wording.</summary>
    Reworded,

    /// <summary>Approved: a where() integer whose magnitude is outside Int32 (either sign), other than <see cref="Int32Minimum"/>.</summary>
    Int32Overflow,

    /// <summary>
    /// Approved: the where() integer -2147483648 (any leading zeros). The published parser reads the unsigned magnitude
    /// 2147483648 before applying the sign, and that magnitude is not an Int32 literal.
    /// </summary>
    Int32Minimum,

    /// <summary>Approved: a where() decimal outside System.Decimal.</summary>
    DecimalOutOfRange,

    /// <summary>Approved: a name the published grammar reserves (and, or, xor, implies, div, mod, true, false; as, is, in, contains as type names).</summary>
    ReservedName,

    /// <summary>Approved: a where() string whose first escaped surrogate is a high unit immediately followed by an escaped low unit.</summary>
    EscapedSurrogatePair,

    /// <summary>Approved: a where() string whose first escaped surrogate is not the start of an escaped pair.</summary>
    LoneEscapedSurrogate,

    /// <summary>Approved parse-time rule (e): a where() path with more than 64 names, refused at the 65th.</summary>
    WherePathBound,

    /// <summary>Anything else: a defect.</summary>
    Unexpected,
}
