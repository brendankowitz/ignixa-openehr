// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The XML samples beside the CNF templates. Each valid one is read, keeps its content, is written without schema diagnostics
/// and is stable through JSON; its own text breaks the schema by element order at most. Each other one is named in
/// <see cref="CnfTemplateXmlFixtures.Invalid"/> with its defect and pinned to its exact result.
/// </summary>
public class CnfTemplateXmlFixtureTests
{
    // Common.xsd (LOCATABLE) is the sequence name, uid, links, archetype_details, feeder_audit.
    private const string ArchetypeDetailsBeforeName =
        "The element 'content' in namespace 'http://schemas.openehr.org/v2' has invalid child element 'archetype_details' "
        + "in namespace 'http://schemas.openehr.org/v2'. List of possible elements expected: 'name' in namespace 'http://schemas.openehr.org/v2'.";

    public static TheoryData<string> Valid => CnfTemplateXmlFixtures.Valid;

    public static TheoryData<string> Refused => CnfTemplateXmlFixtures.Refused;

    public static TheoryData<string> ReadButInvalid => CnfTemplateXmlFixtures.ReadButInvalid;

    [Fact]
    public void GivenTheVendoredSamples_WhenEnumerated_ThenEachIsValidOrNamedOnceAsInvalid()
    {
        var invalid = CnfTemplateXmlFixtures.Invalid.Select(sample => sample.Path).ToList();

        invalid.ShouldBeUnique();
        invalid.Except(CnfTemplateXmlFixtures.AllPaths()).ShouldBeEmpty();
        CnfTemplateXmlFixtures.Invalid.ShouldAllBe(sample => (sample.ReaderError != null) != (sample.SchemaDiagnostics.Count > 0));

        // The counts ADR 2613 states (M1 acceptance item 3).
        CnfTemplateXmlFixtures.AllPaths().Count.ShouldBe(63);
        invalid.Count.ShouldBe(18);
        CnfTemplateXmlFixtures.Invalid.Count(sample => sample.ReaderError is not null).ShouldBe(5);
    }

    [Theory]
    [MemberData(nameof(Valid))]
    public void GivenValidSample_WhenValidatedAsInput_ThenOnlyItsElementOrderIsReported(string path)
    {
        var text = Encoding.UTF8.GetString(CnfTemplateXmlFixtures.ReadBytes(path))
            .Replace(OpenEhrXml.V1NamespaceUri, OpenEhrXml.V2NamespaceUri, StringComparison.Ordinal);

        Messages(ItsXmlSchemas.Validate(text)).ShouldAllBe(message => message == ArchetypeDetailsBeforeName, path);
    }

    [Theory]
    [MemberData(nameof(Valid))]
    public void GivenValidSample_WhenReadAndWritten_ThenItsContentIsKeptInSchemaOrder(string path)
    {
        var model = Read(path);

        XmlContentComparer.FirstDifference(CnfTemplateXmlFixtures.ReadBytes(path), OpenEhrXml.Serialize(model, OpenEhrXmlNamespace.V1)).ShouldBeNull(path);
        ItsXmlSchemas.Validate(OpenEhrXml.Serialize(model)).ShouldBeEmpty(path);
    }

    [Theory]
    [MemberData(nameof(Valid))]
    public void GivenValidSample_WhenRoundTrippedThroughJsonAndXml_ThenBothAreStable(string path)
    {
        var model = Read(path);
        var xml = OpenEhrXml.Serialize(model);
        var json = OpenEhrJson.Serialize(model);

        var fromJson = OpenEhrJson.Deserialize(json, RmTypeName(path));
        var fromXml = OpenEhrXml.Deserialize(xml, RmTypeName(path));

        OpenEhrXml.Serialize(fromJson).ShouldBe(xml, path);
        OpenEhrJson.Serialize(fromXml).ShouldBe(json, path);
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void GivenSampleTheReaderRefuses_WhenRead_ThenItsPinnedErrorIsReported(string path)
    {
        Should.Throw<OpenEhrXmlException>(() => Read(path)).Message.ShouldBe(CnfTemplateXmlFixtures.InvalidSample(path).ReaderError);
    }

    [Theory]
    [MemberData(nameof(ReadButInvalid))]
    public void GivenInvalidSampleTheReaderReads_WhenWritten_ThenItsContentIsKeptAndOnlyItsPinnedDiagnosticsAreReported(string path)
    {
        var model = Read(path);

        XmlContentComparer.FirstDifference(CnfTemplateXmlFixtures.ReadBytes(path), OpenEhrXml.Serialize(model, OpenEhrXmlNamespace.V1)).ShouldBeNull(path);
        Messages(ItsXmlSchemas.Validate(OpenEhrXml.Serialize(model))).ShouldBe(CnfTemplateXmlFixtures.InvalidSample(path).SchemaDiagnostics, path);
    }

    private static object Read(string path)
    {
        using var input = new MemoryStream(CnfTemplateXmlFixtures.ReadBytes(path));
        return OpenEhrXml.Deserialize(input, RmTypeName(path));
    }

    private static string RmTypeName(string path) =>
        path.Contains(".version.", StringComparison.Ordinal) || path.Contains("/versioned/", StringComparison.Ordinal) ? "ORIGINAL_VERSION" : "COMPOSITION";

    /// <summary>The diagnostics without their "Error at line:position: " prefix.</summary>
    private static IEnumerable<string> Messages(IReadOnlyList<string> diagnostics) =>
        diagnostics.Select(diagnostic => diagnostic[(diagnostic.IndexOf(": ", StringComparison.Ordinal) + 2)..]);
}
