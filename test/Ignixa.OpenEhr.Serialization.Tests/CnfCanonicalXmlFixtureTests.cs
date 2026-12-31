// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The openEHR CNF Robot canonical XML compositions (namespace v1, as EHRbase writes them) read as COMPOSITION, and their
/// XML -> model -> JSON -> model -> XML path is stable; the malformed ones fail with the fixed malformed error.
/// </summary>
public class CnfCanonicalXmlFixtureTests
{
    /// <summary>
    /// Positive fixtures whose own text the vendored XSDs reject, with the exact diagnostics (errors and warnings) they produce.
    /// Each is a fixture-vs-XSD incompatibility the reader tolerates (it does not enforce element order), never a weakening of
    /// the validator.
    /// </summary>
    private static readonly Dictionary<string, string[]> PinnedSchemaDiagnostics = new(StringComparer.Ordinal)
    {
        // The EVALUATION at line 85 writes archetype_details before name. Common.xsd:14-17 (LOCATABLE) is the sequence name, uid,
        // links, archetype_details, feeder_audit. Written back in XSD order the same data is valid (see the test below).
        ["compositions/valid/old_minimal_evaluation.composition.participations.xml"] =
        [
            "Error at 86:6: The element 'content' in namespace 'http://schemas.openehr.org/v2' has invalid child element 'archetype_details' "
            + "in namespace 'http://schemas.openehr.org/v2'. List of possible elements expected: 'name' in namespace 'http://schemas.openehr.org/v2'.",
        ],
    };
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
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenValidatedAsInputAgainstTheSchemas_ThenOnlyItsPinnedDiagnosticsAreReported(string path)
    {
        string[] expected = PinnedSchemaDiagnostics.GetValueOrDefault(path) ?? [];

        var errors = ItsXmlSchemas.Validate(AsV2(CnfXmlFixtures.ReadBytes(path)));

        errors.ShouldBe(expected, Case.Sensitive, path);
    }

    [Theory]
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenReadAndWrittenInXsdOrder_ThenTheOutputHasNoSchemaDiagnostics(string path)
    {
        // The validator stops checking an element's content at its first out-of-order child, so a pinned fixture is also
        // written back in XSD order and validated in full: its data, as opposed to its element order, must conform.
        using var input = new MemoryStream(CnfXmlFixtures.ReadBytes(path));
        var composition = OpenEhrXml.Deserialize<Composition>(input);

        var errors = ItsXmlSchemas.Validate(OpenEhrXml.SerializeToUtf8Bytes(composition));

        errors.ShouldBeEmpty(path);
    }

    [Theory]
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenReadAndWritten_ThenItsContentIsKept(string path)
    {
        var bytes = CnfXmlFixtures.ReadBytes(path);
        using var input = new MemoryStream(bytes);

        var xml = OpenEhrXml.Serialize(OpenEhrXml.Deserialize<Composition>(input), OpenEhrXmlNamespace.V1);

        XmlContentComparer.FirstDifference(bytes, xml).ShouldBeNull(path);
    }

    [Fact]
    public void GivenThePinnedSchemaDiagnostics_WhenComparedWithTheFixtures_ThenEachNamesAPositiveFixture()
    {
        PinnedSchemaDiagnostics.Keys.Except(Compositions.Select<object[], string>(row => (string)row[0])).ShouldBeEmpty();
    }

    /// <summary>
    /// The fixture text with the v1 namespace URI replaced by v2. The vendored XSDs are the RM 1.1.0 schemas, whose target namespace
    /// is v2; v1 is the namespace EHRbase and the CNF fixtures use for the same element vocabulary, so only the URI is mapped.
    /// </summary>
    private static string AsV2(byte[] fixture) =>
        Encoding.UTF8.GetString(fixture).Replace(OpenEhrXml.V1NamespaceUri, OpenEhrXml.V2NamespaceUri, StringComparison.Ordinal);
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
