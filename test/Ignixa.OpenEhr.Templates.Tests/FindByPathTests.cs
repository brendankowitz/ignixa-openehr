// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>Archetype path lookup over a parsed template.</summary>
public class FindByPathTests
{
    private static readonly OperationalTemplate VitalSigns = Fixtures.Parse("valid_templates/all_types/ehrn_vital_signs.v2.opt");

    [Fact]
    public void GivenRootPath_WhenFinding_ThenTheDefinitionIsReturned()
    {
        VitalSigns.FindByPath("/").ShouldBe([VitalSigns.Definition]);
    }

    [Fact]
    public void GivenPathWithoutPredicate_WhenFinding_ThenEveryChildOfTheAttributeIsReturnedInDocumentOrder()
    {
        var content = VitalSigns.FindByPath("/content[openEHR-EHR-SECTION.vital_signs.v1]/items");
        var expected = VitalSigns.FindByPath("/content[openEHR-EHR-SECTION.vital_signs.v1]")
            .ShouldHaveSingleItem().Children.Single(a => a.RmAttributeName == "items").Children;

        content.ShouldBe(expected);
        content.Count.ShouldBeGreaterThan(1);
    }

    [Fact]
    public void GivenUnknownSegmentOrPredicate_WhenFinding_ThenNothingIsReturned()
    {
        VitalSigns.FindByPath("/nonexistent").ShouldBeEmpty();
        VitalSigns.FindByPath("/content[openEHR-EHR-SECTION.unknown.v1]").ShouldBeEmpty();
        VitalSigns.FindByPath("/content[at0000]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("content")]
    [InlineData("//content")]
    [InlineData("/context/")]
    [InlineData("/content[")]
    [InlineData("/content[]")]
    [InlineData("/[at0001]")]
    [InlineData("/content]")]
    [InlineData("/content[a]x")]
    public void GivenMalformedPath_WhenFinding_ThenFormatExceptionIsThrown(string path)
    {
        Should.Throw<FormatException>(() => VitalSigns.FindByPath(path));
    }

    [Fact]
    public void GivenNullPath_WhenFinding_ThenArgumentNullExceptionIsThrown()
    {
        Should.Throw<ArgumentNullException>(() => VitalSigns.FindByPath(null!));
    }

    [Fact]
    public void GivenPredicateContainingSlash_WhenFinding_ThenTheSlashInsideBracketsDoesNotSplitTheSegment()
    {
        // Bracket-aware splitting: a '/' inside a predicate belongs to the predicate.
        VitalSigns.FindByPath("/content[a/b]").ShouldBeEmpty();
    }
}
