// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The finest component an ISO 8601 date, time or date-time value specifies. Ordered from coarsest to finest.
/// </summary>
public enum TemporalPrecision
{
    /// <summary>Only the year is specified.</summary>
    Year,

    /// <summary>Year and month are specified.</summary>
    Month,

    /// <summary>A full calendar date is specified.</summary>
    Day,

    /// <summary>The hour is the finest component.</summary>
    Hour,

    /// <summary>The minute is the finest component.</summary>
    Minute,

    /// <summary>The second is the finest component, with no fraction.</summary>
    Second,

    /// <summary>A fraction of a second is specified.</summary>
    FractionalSecond,
}
