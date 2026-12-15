// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>What comparing the subjects of a source established (D4).</summary>
internal enum SubjectCheck
{
    /// <summary>No two subjects positively differ.</summary>
    One,

    /// <summary>Two subjects positively differ: the source names more than one person.</summary>
    Several,

    /// <summary>The comparison would take more than the call's work budget or reference resolutions, so one subject is not established.</summary>
    TooMuchWork,

    /// <summary>
    /// A subject or patient the source supplied, or an identifier of the resource one resolves to, was dropped by
    /// admission, wholly or in part, or more positions were dropped
    /// than are retained: a subject it would name is unknown, so one subject is not established.
    /// </summary>
    Unreadable,

    /// <summary>A subject Reference or its target is protected by a label the destination does not carry.</summary>
    Withheld,
}
