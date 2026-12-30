// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>The kinds of text a path can end on, by the RM type that owns the text. They decide how a string compares with it.</summary>
[Flags]
internal enum AqlTextOwners
{
    /// <summary>No kind.</summary>
    None = 0,

    /// <summary>A DV_DATE_TIME, compared by instant.</summary>
    DateTime = 1,

    /// <summary>A DV_DATE, compared by day, month or year.</summary>
    Date = 2,

    /// <summary>A DV_TIME, compared by time of day.</summary>
    Time = 4,

    /// <summary>A DV_DURATION, compared by its seconds.</summary>
    Duration = 8,

    /// <summary>Anything else, compared by its characters.</summary>
    Text = 16,

    /// <summary>The three types that have no instant.</summary>
    Partial = Date | Time | Duration,

    /// <summary>Every kind: only the stored owner type tells, row by row.</summary>
    Any = DateTime | Partial | Text,
}
