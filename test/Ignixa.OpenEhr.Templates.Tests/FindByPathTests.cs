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
        VitalSigns.FindByPath("/content[openEHR-EHR-SECTION.vital_signs.v1.0.2]").ShouldBeEmpty();
        VitalSigns.FindByPath("/content[at0000]").ShouldBeEmpty();
        VitalSigns.FindByPath("/content[at0000.1]").ShouldBeEmpty();
    }

    [Fact]
    public void GivenNamespacedArchetypeId_WhenFinding_ThenTheArchetypeRootWithThatIdIsReturned()
    {
        const string id = "org.openehr::openEHR-EHR-OBSERVATION.namespaced.v1";
        var history = SyntheticOpt.Attribute("data", SyntheticOpt.ComplexObject("HISTORY", "at0001"));
        var root =
            "<children xsi:type=\"C_ARCHETYPE_ROOT\"><rm_type_name>OBSERVATION</rm_type_name>" +
            $"{SyntheticOpt.Occurrences("0", "1")}<node_id>at0000</node_id>{history}" +
            $"<archetype_id><value>{id}</value></archetype_id></children>";
        var template = Fixtures.ParseXml(SyntheticOpt.Template(SyntheticOpt.Attribute("content", root)));

        template.FindByPath($"/content[{id}]").ShouldHaveSingleItem().ShouldBeOfType<CArchetypeRoot>().ArchetypeId.ShouldBe(id);
        template.FindByPath($"/content[{id}]/data[at0001]").ShouldHaveSingleItem().RmTypeName.ShouldBe("HISTORY");
        template.FindByPath("/content[openEHR-EHR-OBSERVATION.namespaced.v1]").ShouldBeEmpty();
        template.FindByPath("/content[com.example::openEHR-EHR-OBSERVATION.namespaced.v1]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/content[at0001,'Vital signs']")]
    [InlineData("/content[at0001, 'Vital signs']")]
    [InlineData("/content[name/value='Vital signs']")]
    [InlineData("/content[at0001 and name/value='Vital signs']")]
    [InlineData("/content[openEHR-EHR-SECTION.vital_signs.v1,'Vital signs']")]
    [InlineData("/content[1]")]
    [InlineData("/content[vital_signs]")]
    [InlineData("/nonexistent/items[at0001,'Vital signs']")]
    [InlineData("/content[org.openehr::at0001]")]
    [InlineData("/content[::openEHR-EHR-SECTION.vital_signs.v1]")]
    [InlineData("/content[org..openehr::openEHR-EHR-SECTION.vital_signs.v1]")]
    [InlineData("/content[1org::openEHR-EHR-SECTION.vital_signs.v1]")]
    [InlineData("/content[org.openehr:openEHR-EHR-SECTION.vital_signs.v1]")]
    public void GivenUnsupportedPredicate_WhenFinding_ThenArgumentExceptionIsThrown(string path)
    {
        var error = Should.Throw<ArgumentException>(() => VitalSigns.FindByPath(path));

        error.ParamName.ShouldBe("path");
        error.Message.ShouldContain("unsupported predicate");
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
        // Bracket-aware splitting: a '/' inside a predicate belongs to the predicate, so the segment is
        // well-formed (no FormatException) and is rejected only as an unsupported name predicate.
        Should.Throw<ArgumentException>(() => VitalSigns.FindByPath("/content[name/value='Vital signs']"))
            .ShouldNotBeOfType<ArgumentNullException>();
    }
}
