// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>How an aligned member differs between our canonical readback and EHRbase's.</summary>
public enum CanonicalChange
{
    /// <summary>Only our readback has the member or list item.</summary>
    OursOnly,

    /// <summary>Only EHRbase's readback has the member or list item.</summary>
    OracleOnly,

    /// <summary>Both have the member, with different values (or different JSON kinds).</summary>
    Differs,

    /// <summary>A list whose aligned items are in a different order.</summary>
    Order,
}
