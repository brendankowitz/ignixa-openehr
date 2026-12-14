// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.InboundTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// R11-3: a value admission took a member from is not the value supplied. A malformed comparator is dropped at admission,
/// and converting the rest would turn "&lt;120" into an exact 120, which the valid comparator is refused for. Such a
/// value is not converted: one positioned, value-free Unmapped issue at the mapping, and nothing written.
/// </summary>
public class ToOpenEhrIncompleteValueTests
{
    [Theory]
    [InlineData("\"comparator\":[\"<\"],")]
    [InlineData("\"comparator\":{},")]
    [InlineData("\"_value\":{\"extension\":\"x\"},")]
    [InlineData("\"comparatr\":\"<\",")]
    [InlineData("\"_value\":{\"comparator\":\"<\"},")]
    public void GivenASystolicQuantityAMemberOfWhichHasNoR4Form_WhenConverted_ThenTheMagnitudeIsNotWritten(string member)
    {
        var result = Run(member);

        var composition = InboundHarness.Value(result);
        ToOpenEhrWalkTests.Magnitudes(composition, Systolic).ShouldBeEmpty(InboundHarness.Describe(result));
        ToOpenEhrWalkTests.Magnitudes(composition, Diastolic).ShouldBe([80]);
        var issue = result.Issues.Where(issue => issue.MappingName == "value" && issue.Code == FhirConnectIssueCodes.InvalidValue).ShouldHaveSingleItem(InboundHarness.Describe(result));
        (issue.Category, issue.FhirPath, issue.Severity).ShouldBe((FhirConnectIssueCategory.SourceData, "Observation.component[2].valueQuantity", FhirConnectIssueSeverity.Warning));
        issue.Message.ShouldBe("a member of the value does not have its R4 JSON form and was not read, so the rest of the value is not converted");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenASystolicQuantityWithAValidComparator_WhenConverted_ThenItIsStillRefusedAtTheTemplate()
    {
        var result = Run("\"comparator\":\"<\",");

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), Systolic).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.MappingName == "value" && issue.Code == FhirConnectIssueCodes.TemplateConstraint, InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.MappingName == "value" && issue.Code == FhirConnectIssueCodes.InvalidValue, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAWellFormedSystolicQuantity_WhenConverted_ThenItIsWritten()
    {
        var result = Run(string.Empty);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), Systolic).ShouldBe([120], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.InvalidValue, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAnUnknownMemberOfTheComponentBesideTheQuantity_WhenConverted_ThenTheQuantityIsStillWrittenAndTheMemberIsLossy()
    {
        // A component is a part of the resource, not a data value: its unknown member is ignored, as at the resource.
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"valueQuantity\":{\"value\":120,", "\"foo\":1,\"valueQuantity\":{\"value\":120,", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), Systolic).ShouldBe([120], InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.InvalidValue).ShouldHaveSingleItem(InboundHarness.Describe(result))
            .FhirPath.ShouldBe("Observation.component[2]");
    }

    // The systolic component (the third) gets the member; the diastolic one stays well formed.
    private static FhirConnectResult<Composition> Run(string member) =>
        ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings,
            ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"valueQuantity\":{\"value\":120,", "\"valueQuantity\":{\"value\":120," + member, StringComparison.Ordinal));
}
