// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Guards of the KDS parity exception lists: each pins the data-type converter behaviour an exception category rests
/// on. A failure prompts a review of that category against the goldens before changing <see cref="KdsParityExceptions"/>.
/// </summary>
public class DataTypeGapGuardTests
{
    private static readonly DataTypeConverter Converter = new();

    [Fact]
    public void GivenADvCodedText_WhenConvertingToIdentifier_ThenItIsStillUnmapped()
    {
        var result = Converter.ToFhir(Coded("MII_0000001", "MII_0000001"), "Identifier", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenACodedTextWithoutPreferredTerm_WhenConvertingToCodeableConcept_ThenTheCodingHasNoDisplay()
    {
        var result = Converter.ToFhir(Coded("Leukocytes [#/volume] in Blood", "26464-8"), "CodeableConcept", ConversionOptions.Default);

        var concept = result.Value.ShouldNotBeNull().Value.AsObject();
        concept["coding"]!.AsArray()[0]!.AsObject().ContainsKey("display").ShouldBeFalse();
        ((string?)concept["text"]).ShouldBe("Leukocytes [#/volume] in Blood");
    }

    [Fact]
    public void GivenAQuantityWithoutUnitsDisplayName_WhenConvertingToQuantity_ThenItHasNoUnit()
    {
        var result = Converter.ToFhir(new DvQuantity { Magnitude = 17.0, Units = "/nL" }, "Quantity", ConversionOptions.Default);

        var quantity = result.Value.ShouldNotBeNull().Value.AsObject();
        quantity.ContainsKey("unit").ShouldBeFalse();
        ((string?)quantity["code"]).ShouldBe("/nL");
    }

    [Theory]
    [InlineData("dateTime")]
    [InlineData("instant")]
    public void GivenADateTimeWithoutOffset_WhenConvertingToDateTimeOrInstant_ThenItIsStillUnmapped(string target)
    {
        var result = Converter.ToFhir(new DvDateTime { Value = "2022-02-03T05:05:06" }, target, ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    private static DvCodedText Coded(string value, string code) => new()
    {
        Value = value,
        DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "http://loinc.org" }, CodeString = code },
    };
}
