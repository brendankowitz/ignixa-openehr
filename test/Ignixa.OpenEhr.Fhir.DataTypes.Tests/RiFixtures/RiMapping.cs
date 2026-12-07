// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>One RI mapping folder this converter implements: the dispatch types the golden runner converts through.</summary>
/// <param name="Id">The RI mapping id, which is also the fixture folder name.</param>
/// <param name="RmType">The <c>targetRmType</c> passed to <see cref="DataTypeConverter.ToOpenEhr"/>.</param>
/// <param name="FhirType">The <c>targetFhirType</c> passed to <see cref="DataTypeConverter.ToFhir"/>.</param>
/// <param name="PrimitiveEnvelope">
/// The RI writes this mapping's FHIR primitive as <c>{"value": ..., "extension": [...]}</c> rather than as a bare
/// JSON value, so the runner reads and writes that shape. This is a shape translation between the RI's envelope
/// and <see cref="FhirValue.Value"/>/<see cref="FhirValue.PrimitiveElement"/>, not a value normalization.
/// </param>
internal sealed record RiMapping(string Id, string RmType, string FhirType, bool PrimitiveEnvelope);