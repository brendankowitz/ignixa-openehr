// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>How an aligned member differs between the composition we read and EHRbase's canonical readback.</summary>
internal enum CompositionChange
{
    /// <summary>Only our composition has the member or list item.</summary>
    OursOnly,

    /// <summary>Only EHRbase's canonical readback has the member or list item.</summary>
    OracleOnly,

    /// <summary>Both have the member, with different values (or different JSON kinds).</summary>
    Differs,

    /// <summary>A list whose aligned items are in a different order.</summary>
    Order,
}
