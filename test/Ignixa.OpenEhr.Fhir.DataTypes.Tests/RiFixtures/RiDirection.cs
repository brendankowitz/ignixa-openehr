// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>A conversion direction, spelled as the RI's <c>.pairing.json</c> markers spell it.</summary>
public enum RiDirection
{
    /// <summary><c>toFhir</c>: the <c>.openehr.json</c> side is converted and compared with the <c>.fhir.json</c> side.</summary>
    ToFhir,

    /// <summary><c>toOpenehr</c>: the <c>.fhir.json</c> side is converted and compared with the <c>.openehr.json</c> side.</summary>
    ToOpenEhr,
}
