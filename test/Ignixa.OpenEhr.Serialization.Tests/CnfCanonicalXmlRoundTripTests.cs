// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Every CNF canonical JSON fixture (compositions, EHR_STATUSes and the audits and versions of contribution payloads)
/// survives JSON -> model -> XML -> model -> JSON in both namespace profiles: the JSON written from the XML-read model is
/// byte-equal to the JSON written from the JSON-read model, it matches the input by <see cref="SemanticJsonComparer"/> with
/// temporal text unchanged, and writing the XML-read model again is a fixed point.
/// </summary>
public class CnfCanonicalXmlRoundTripTests
{
    private static readonly OpenEhrXmlNamespace[] Profiles = [OpenEhrXmlNamespace.V2, OpenEhrXmlNamespace.V1];

    public static TheoryData<string, OpenEhrXmlNamespace> Compositions => InBothProfiles(CnfFixtures.Compositions);

    public static TheoryData<string, OpenEhrXmlNamespace> EhrStatuses => InBothProfiles(CnfFixtures.EhrStatuses);

    public static TheoryData<string, OpenEhrXmlNamespace> Contributions => InBothProfiles(CnfFixtures.Contributions);

    [Theory]
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenRoundTrippedThroughXml_ThenTheJsonIsUnchanged(string path, OpenEhrXmlNamespace ns)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        AssertRoundTrips(input.RootElement, "COMPOSITION", ns, path);
    }

    [Theory]
    [MemberData(nameof(EhrStatuses))]
    public void GivenEhrStatusFixture_WhenRoundTrippedThroughXml_ThenTheJsonIsUnchanged(string path, OpenEhrXmlNamespace ns)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        AssertRoundTrips(input.RootElement, "EHR_STATUS", ns, path);
    }

    [Theory]
    [MemberData(nameof(Contributions))]
    public void GivenContributionPayloadFixture_WhenItsAuditAndVersionsAreRoundTrippedThroughXml_ThenTheJsonIsUnchanged(string path, OpenEhrXmlNamespace ns)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        AssertRoundTrips(input.RootElement.GetProperty("audit"), "AUDIT_DETAILS", ns, path);
        foreach (var version in input.RootElement.GetProperty("versions").EnumerateArray())
        {
            AssertRoundTrips(version, "ORIGINAL_VERSION", ns, path);
        }
    }

    [Fact]
    public void GivenCompositionWithTemporalValues_WhenRoundTrippedThroughXml_ThenTemporalValuesWereActuallyCompared()
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes("query/data_load/compositions/all_types.composition.json"));
        var model = OpenEhrJson.Deserialize(input.RootElement.GetRawText(), "COMPOSITION");

        using var output = JsonDocument.Parse(OpenEhrJson.SerializeToUtf8Bytes(OpenEhrXml.Deserialize(OpenEhrXml.Serialize(model), "COMPOSITION")));

        TemporalTextComparer.Compare(input.RootElement, output.RootElement).Compared.ShouldBeGreaterThan(10);
    }

    private static void AssertRoundTrips(JsonElement input, string rmTypeName, OpenEhrXmlNamespace ns, string path)
    {
        var fromJson = OpenEhrJson.Deserialize(input.GetRawText(), rmTypeName);
        var xml = OpenEhrXml.Serialize(fromJson, ns);

        var fromXml = OpenEhrXml.Deserialize(xml, rmTypeName);

        OpenEhrXml.Serialize(fromXml, ns).ShouldBe(xml, path);
        var json = OpenEhrJson.SerializeToUtf8Bytes(fromXml);
        json.ShouldBe(OpenEhrJson.SerializeToUtf8Bytes(fromJson), path);
        using var output = JsonDocument.Parse(json);
        SemanticJsonComparer.FirstDifference(input, output.RootElement, rmTypeName).ShouldBeNull(path);
        TemporalTextComparer.Compare(input, output.RootElement).Difference.ShouldBeNull(path);
    }

    private static TheoryData<string, OpenEhrXmlNamespace> InBothProfiles(TheoryData<string> paths)
    {
        var rows = new TheoryData<string, OpenEhrXmlNamespace>();
        foreach (var row in paths.Select<object[], string>(row => (string)row[0]))
        {
            foreach (var profile in Profiles)
            {
                rows.Add(row, profile);
            }
        }

        return rows;
    }
}
