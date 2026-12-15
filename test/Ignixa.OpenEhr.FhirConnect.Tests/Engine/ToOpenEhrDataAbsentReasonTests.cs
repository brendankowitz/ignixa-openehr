// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The data-absent-reason role of an ELEMENT (design sections 4 and 5): when a value mapping selects an absent
/// <c>value[x]</c> of an element whose R4 definition gives it a sibling <c>dataAbsentReason</c> (an Observation or one of
/// its components), that reason, which says why the value is absent, is the ELEMENT's null flavour. Nothing is invented:
/// without a reason nothing is written.
/// </summary>
public class ToOpenEhrDataAbsentReasonTests
{
    private const string Items = "$archetype/data[at0001]/events[at0002]/data[at0003]/items";
    private const string SystolicQuantity = "\"valueQuantity\":{\"value\":120,\"code\":\"mm[Hg]\"}";
    private const string NotPerformed = """
        "dataAbsentReason":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/data-absent-reason","code":"not-performed"}],"text":"SECRET-reason"}
        """;

    private static DvCodedText NullFlavour(Composition composition, string element) =>
        InboundHarness.Select(composition, element + "/null_flavour").ShouldHaveSingleItem().ShouldBeOfType<DvCodedText>();

    [Fact]
    public void GivenAComponentWithADataAbsentReasonInsteadOfAValue_WhenItsValueIsMapped_ThenTheReasonIsTheElementsNullFlavour()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace(SystolicQuantity, NotPerformed, StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        var composition = InboundHarness.Value(result);
        var flavour = NullFlavour(composition, InboundTemplate.Systolic);
        flavour.DefiningCode!.TerminologyId!.Value.ShouldBe("openehr");
        flavour.DefiningCode.CodeString.ShouldBe("253");
        InboundHarness.Select(composition, InboundTemplate.Systolic + "/value").ShouldBeEmpty();
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Diastolic).ShouldBe([80]);

        // not-performed has no exact openEHR null flavour: the converter maps it to unknown and reports the loss there.
        var loss = result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.DataType).ShouldHaveSingleItem(InboundHarness.Describe(result));
        loss.FhirPath.ShouldBe("Observation.component[2].dataAbsentReason");
        loss.OpenEhrPath.ShouldBe(InboundTemplate.Systolic);
        loss.MappingName.ShouldBe("value");
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.UnmappedSource && issue.FhirPath!.Contains("dataAbsentReason", StringComparison.Ordinal));
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Theory]
    [InlineData("items[at0004]")]
    [InlineData("items[at0004]/value")]
    public void GivenEitherSpellingOfAnElementsValueTarget_WhenTheValueIsAbsentWithAReason_ThenTheReasonIsTheElementsNullFlavour(string target)
    {
        // An explicit …/value target writes the same value as the ELEMENT target, so it takes the same null-flavour role.
        var mappings = ToOpenEhrWalkTests.PressureMappings.Replace("openehr: \"items[at0004]\"", $"openehr: \"{target}\"", StringComparison.Ordinal);
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace(SystolicQuantity, NotPerformed, StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(mappings, json);

        var composition = InboundHarness.Value(result);
        NullFlavour(composition, InboundTemplate.Systolic).DefiningCode!.CodeString.ShouldBe("253");
        InboundHarness.Select(composition, InboundTemplate.Systolic + "/value").ShouldBeEmpty();
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Diastolic).ShouldBe([80]);
    }

    [Fact]
    public void GivenAnAbsentValueMappedToALeafThatIsNotAnElementsValue_WhenItHasAReason_ThenNoNullFlavourIsWritten()
    {
        // An event's time is a leaf too, but no null flavour belongs to it: only an ELEMENT's value takes the reason.
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: "," + NotPerformed);

        var result = ToOpenEhrWalkTests.Run(
            ToOpenEhrWalkTests.PressureMappings + "\n- name: \"measured\"\n  with: { fhir: \"$resource.value\", openehr: \"$archetype/data[at0001]/events[at0002]/time\" }", json);

        var composition = InboundHarness.Value(result);
        InboundHarness.Select(composition, InboundTemplate.Event + "/time").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-01T10:00:00+01:00");
        result.Issues.ShouldNotContain(issue => issue.MappingName == "measured", InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnmappedSource && issue.FhirPath == "Observation.dataAbsentReason", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAnObservationWithADataAbsentReasonInsteadOfAValue_WhenItsValueIsMapped_ThenTheReasonIsTheElementsNullFlavour()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: "," + NotPerformed);

        var result = ToOpenEhrWalkTests.Run(
            ToOpenEhrWalkTests.PressureMappings + $"\n- name: \"measured\"\n  with: {{ fhir: \"$resource.value\", openehr: \"{Items}[at0008]\" }}", json);

        var composition = InboundHarness.Value(result);
        NullFlavour(composition, InboundTemplate.Either).DefiningCode!.CodeString.ShouldBe("253");
        InboundHarness.Select(composition, InboundTemplate.Either + "/value").ShouldBeEmpty();
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBe([120]);
    }

    [Fact]
    public void GivenAnAbsentValueWithoutADataAbsentReason_WhenItsValueIsMapped_ThenNothingIsWritten()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace(SystolicQuantity, "\"text\":\"none\"", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        var composition = InboundHarness.Value(result);
        InboundHarness.Select(composition, InboundTemplate.Systolic).ShouldBeEmpty();
        result.Issues.ShouldNotContain(issue => issue.MappingName == "value", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAnAbsentValueOfAnElementWithoutADataAbsentReasonMember_WhenItsValueIsMapped_ThenNoReasonIsLookedFor()
    {
        // Quantity.value is absent, but a Quantity has no dataAbsentReason sibling: nothing is read in its place.
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: ""","valueQuantity":{"code":"mm[Hg]"}""");

        var result = ToOpenEhrWalkTests.Run(
            ToOpenEhrWalkTests.PressureMappings + $"\n- name: \"measured\"\n  with: {{ fhir: \"$resource.valueQuantity.value\", openehr: \"{Items}[at0008]\" }}", json);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Either).ShouldBeEmpty();
        result.Issues.ShouldNotContain(issue => issue.MappingName == "measured", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenADataAbsentReasonAndAValueMappedToTheSameElement_WhenConverted_ThenTheValueIsKeptAndTheReasonIsNotWritten()
    {
        // R4 obs-6 forbids both; a source that has both keeps its value, since only an absent value[x] consults the reason.
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace(SystolicQuantity, SystolicQuantity + "," + NotPerformed, StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        var composition = InboundHarness.Value(result);
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBe([120]);
        InboundHarness.Select(composition, InboundTemplate.Systolic + "/null_flavour").ShouldBeEmpty();
        result.Fidelity.ShouldNotBe(Fidelity.Lossless);
    }
}
