// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The part of a positioned string an <see cref="SdtIssue"/> is about; its <see cref="SdtIssue.Span"/> lies in that string.</summary>
public enum SdtIssueKind
{
    /// <summary>A character that the language does not allow, or text that is not valid UTF-16.</summary>
    Character,

    /// <summary>A missing or malformed field segment: the composition root, a path segment or a context field.</summary>
    Segment,

    /// <summary>A missing or malformed occurrence index after <c>:</c>.</summary>
    Index,

    /// <summary>A missing or malformed attribute suffix after <c>|</c>.</summary>
    Suffix,

    /// <summary>A malformed archetype path carried as a value.</summary>
    Path,

    /// <summary>A malformed row of a compact identifier list (<c>issuer::assigner::id::type;...</c>).</summary>
    Identifier,

    /// <summary>A format limit of <see cref="SdtFormatOptions"/> was exceeded.</summary>
    Limit,
}
