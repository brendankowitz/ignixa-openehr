// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>The kinds of value whose text a path can reach, which decide how a string operand compares with it.</summary>
[Flags]
internal enum AqlTextOwners
{
    /// <summary>No kind.</summary>
    None = 0,

    /// <summary>A DV_DATE_TIME, compared by instant.</summary>
    DateTime = 1,

    /// <summary>A DV_DATE, DV_TIME or DV_DURATION, which no date-time compares with.</summary>
    Partial = 2,

    /// <summary>Anything else, compared by its characters.</summary>
    Text = 4,

    /// <summary>Every kind: only the stored owner type tells, row by row.</summary>
    Any = DateTime | Partial | Text,
}
