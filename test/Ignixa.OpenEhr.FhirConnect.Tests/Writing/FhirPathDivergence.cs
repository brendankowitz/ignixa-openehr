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

    /// <summary>Approved: a where() integer outside Int32 (either sign).</summary>
    Int32Overflow,

    /// <summary>Approved: a where() decimal outside System.Decimal.</summary>
    DecimalOutOfRange,

    /// <summary>Approved: a name the published grammar reserves (and, or, xor, implies, div, mod, true, false; as, is, in, contains as type names).</summary>
    ReservedName,

    /// <summary>Approved: a where() string escaping a UTF-16 surrogate unit.</summary>
    EscapedSurrogate,

    /// <summary>Planned bound, reported for review: a where() path longer than the writer's depth budget.</summary>
    WherePathBound,

    /// <summary>Anything else: a defect.</summary>
    Unexpected,
}
