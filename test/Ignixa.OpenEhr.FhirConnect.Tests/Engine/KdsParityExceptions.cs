// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Decision R4: omit these invalid golden timestamps rather than inventing an offset.</summary>
internal static class KdsParityExceptions
{
    private const string NoOffsetDateTime = "golden is invalid FHIR R4: dateTime/instant with time requires an offset";

    public static readonly IReadOnlyList<ParityException> Approved =
    [
        new("KDS_Laborbericht_bundle.json", "/entry/0/resource/contained/1/receivedTime", "\"2022-02-03T05:05:06\"", null, NoOffsetDateTime),
        new("KDS_Laborbericht_bundle.json", "/entry/0/resource/contained/2/issued", "\"2022-02-03T05:05:06\"", null, NoOffsetDateTime),
    ];
}
