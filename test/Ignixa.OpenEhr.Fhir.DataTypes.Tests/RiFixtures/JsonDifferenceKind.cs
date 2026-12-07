// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>How a produced value differs from its expected fixture at one JSON location.</summary>
internal enum JsonDifferenceKind
{
    /// <summary>The fixture has the member and the produced value does not.</summary>
    Missing,

    /// <summary>The produced value has a member the fixture does not.</summary>
    Added,

    /// <summary>Both have the location and the values differ (including a different array length or JSON kind).</summary>
    Changed,
}
