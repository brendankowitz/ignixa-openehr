// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The openEHR CNF Robot canonical XML compositions (namespace v1, as EHRbase writes them) read as COMPOSITION, and their
/// XML -> model -> JSON -> model -> XML path is stable; the malformed ones fail with the fixed malformed error.
/// </summary>
public class CnfCanonicalXmlFixtureTests
{
    public static TheoryData<string> Compositions => CnfXmlFixtures.Compositions;

    public static TheoryData<string> Malformed => CnfXmlFixtures.Malformed;

    [Fact]
    public void GivenTheVendoredXmlTestData_WhenEnumerated_ThenEveryFileIsPositiveMalformedOrExcluded()
    {
        CnfXmlFixtures.Uncovered().ShouldBeEmpty();
        CnfXmlFixtures.Excluded().ShouldNotBeEmpty();
        CnfXmlFixtures.Excluded().ShouldAllBe(path => path.StartsWith("compositions/TDD/", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenTheVendoredXmlTestData_WhenTheTestsAreBuilt_ThenEveryFileIsCopiedToTheOutput()
    {
        CnfXmlFixtures.NotCopied().ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenReadAndWrittenThroughJson_ThenTheXmlIsStable(string path)
    {
        using var input = new MemoryStream(CnfXmlFixtures.ReadBytes(path));

        var composition = OpenEhrXml.Deserialize<Composition>(input);

        var xml = OpenEhrXml.Serialize(composition, OpenEhrXmlNamespace.V1);
        var throughJson = OpenEhrJson.Deserialize<Composition>(OpenEhrJson.Serialize(composition));
        OpenEhrXml.Serialize(throughJson, OpenEhrXmlNamespace.V1).ShouldBe(xml, path);
        OpenEhrXml.Serialize(OpenEhrXml.Deserialize<Composition>(xml), OpenEhrXmlNamespace.V1).ShouldBe(xml, path);
    }

    [Theory]
    [MemberData(nameof(Malformed))]
    public void GivenFixtureThatIsNotWellFormed_WhenRead_ThenTheFixedMalformedErrorCarriesALineNumber(string path)
    {
        using var input = new MemoryStream(CnfXmlFixtures.ReadBytes(path));

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<Composition>(input));

        error.Reason.ShouldBe("The XML is not well-formed, or uses a DTD or entity reference, which is not allowed");
        error.XmlPath.ShouldBe("/");
        error.LineNumber.ShouldBeGreaterThan(0);
        error.InnerException.ShouldBeNull();
    }
}
