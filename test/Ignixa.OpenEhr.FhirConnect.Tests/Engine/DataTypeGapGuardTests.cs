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
/// on. When the converter changes (for example Merlin's p8b adds DV_CODED_TEXT to code), the guard fails, and the
/// entries of its category in <see cref="KdsParityExceptions"/> must be removed (the parity test then shows whether the
/// output now matches the golden).
/// </summary>
public class DataTypeGapGuardTests
{
    private static readonly DataTypeConverter Converter = new();

    [Fact]
    public void GivenADvCodedText_WhenConvertingToFhirCode_ThenItIsStillUnmapped()
    {
        var result = Converter.ToFhir(Coded("final", "final"), "code", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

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
    public void GivenAWholeDvQuantityMagnitude_WhenConvertingToQuantity_ThenItsJsonValueStillHasNoDecimalScale()
    {
        // Guards the skipped scale assertion in BloodPressureToFhirTests (ScaleBlocked): once the converter writes 501.0
        // this fails, and that test's Skip must be removed.
        var result = Converter.ToFhir(new DvQuantity { Magnitude = 501.0, Units = "mm[Hg]" }, "Quantity", ConversionOptions.Default);

        result.Value.ShouldNotBeNull().Value.AsObject()["value"]!.ToJsonString().ShouldBe("501");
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
