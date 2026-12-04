// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// ADR 2612 acceptance criterion 2: the openEHR CNF canonical JSON fixtures read and write back to the
/// same JSON (see <see cref="SemanticJsonComparer"/> for what "the same" allows), with temporal strings
/// byte-identical.
/// </summary>
public class CnfCanonicalJsonRoundTripTests
{
    public static TheoryData<string> Compositions => CnfFixtures.Compositions;

    public static TheoryData<string> EhrStatuses => CnfFixtures.EhrStatuses;

    public static TheoryData<string> Contributions => CnfFixtures.Contributions;

    public static TheoryData<string> InvalidWrongStructure => CnfFixtures.InvalidWrongStructure;

    public static TheoryData<string> InvalidRmPayloads => CnfFixtures.InvalidRmPayloads;

    [Fact]
    public void GivenTheVendoredFixtures_WhenEnumerated_ThenEveryFileIsPositiveOrAListedNegative()
    {
        CnfFixtures.Uncovered().ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheVendoredFixtures_WhenTheTestsAreBuilt_ThenEveryFileIsCopiedToTheOutput()
    {
        CnfFixtures.NotCopied().ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(InvalidRmPayloads))]
    public void GivenFixtureThatIsNotAValidRmPayload_WhenAVersionIsDeserialized_ThenTheErrorNamesThePathAndTypes(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));
        var version = input.RootElement.GetProperty("versions")[0];

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(version.GetRawText(), "ORIGINAL_VERSION"));

        error.JsonPath.ShouldBe("$.data.versions[0]._type");
        error.Message.ShouldContain("ORIGINAL_VERSION");
        error.Message.ShouldContain("OBJECT_REF");
    }

    [Theory]
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenRoundTripped_ThenTheJsonIsUnchanged(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        AssertRoundTrips(input.RootElement, "COMPOSITION");
    }

    [Theory]
    [MemberData(nameof(EhrStatuses))]
    public void GivenEhrStatusFixture_WhenRoundTripped_ThenTheJsonIsUnchanged(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        AssertRoundTrips(input.RootElement, "EHR_STATUS");
    }

    [Theory]
    [MemberData(nameof(Contributions))]
    public void GivenContributionPayloadFixture_WhenItsVersionsAndAuditAreRoundTripped_ThenTheJsonIsUnchanged(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        // A REST payload, not an RM CONTRIBUTION: round-trip the RM objects it carries.
        input.RootElement.ValueKind.ShouldBe(JsonValueKind.Object);
        if (input.RootElement.TryGetProperty("audit", out var audit))
        {
            AssertRoundTrips(audit, "AUDIT_DETAILS");
        }

        if (input.RootElement.TryGetProperty("versions", out var versions))
        {
            foreach (var version in versions.EnumerateArray())
            {
                AssertRoundTrips(version, "ORIGINAL_VERSION");
            }
        }
    }

    [Theory]
    [MemberData(nameof(InvalidWrongStructure))]
    public void GivenFixtureThatIsNotValidJson_WhenDeserialized_ThenTheErrorCarriesALinePosition(string path)
    {
        var bytes = CnfFixtures.ReadBytes(path);

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<Composition>(bytes));

        // The fixtures lack the opening brace: a syntax error, reported (like every standalone read error) as an
        // OpenEhrJsonException at the root, located in the text by line and byte position.
        error.JsonPath.ShouldBe("$");
        error.LineNumber.ShouldNotBeNull();
        error.BytePositionInLine.ShouldNotBeNull();
        error.Message.ShouldContain($"LineNumber: {error.LineNumber} | BytePositionInLine: {error.BytePositionInLine}");
        error.InnerException.ShouldBeAssignableTo<JsonException>();
    }

    [Fact]
    public void GivenNestedFixtureWithItsOpeningBraceRestored_WhenDeserialized_ThenTheErrorCarriesAJsonPath()
    {
        // Only this fixture is also wrong structurally (its root _type, PLACEHOLDER, is no RM type); the other
        // one is a valid composition once its brace is restored.
        var json = "{" + Encoding.UTF8.GetString(CnfFixtures.ReadBytes("compositions/CANONICAL_JSON/nested.en.v1__invalid_wrong_structure.json"));

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, "COMPOSITION"));

        error.JsonPath.ShouldBe("$._type");
        error.Message.ShouldBe("Unknown RM type 'PLACEHOLDER' at $._type.");
    }

    [Fact]
    public void GivenCompositionWithTemporalValues_WhenRoundTripped_ThenTemporalValuesWereActuallyCompared()
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes("query/data_load/compositions/all_types.composition.json"));

        var output = RoundTrip(input.RootElement, "COMPOSITION");

        TemporalTextComparer.Compare(input.RootElement, output.RootElement).Compared.ShouldBeGreaterThan(10);
    }

    private static void AssertRoundTrips(JsonElement input, string rmTypeName)
    {
        using var output = RoundTrip(input, rmTypeName);

        SemanticJsonComparer.FirstDifference(input, output.RootElement, rmTypeName).ShouldBeNull();
        TemporalTextComparer.Compare(input, output.RootElement).Difference.ShouldBeNull();
    }

    private static JsonDocument RoundTrip(JsonElement input, string rmTypeName)
    {
        var model = OpenEhrJson.Deserialize(input.GetRawText(), rmTypeName);
        var written = OpenEhrJson.SerializeToUtf8Bytes(model);

        // Writing what was read must be a fixed point, which also keeps any inferred _type honest.
        var rewritten = OpenEhrJson.SerializeToUtf8Bytes(OpenEhrJson.Deserialize(Encoding.UTF8.GetString(written), rmTypeName));
        rewritten.ShouldBe(written);

        return JsonDocument.Parse(written);
    }
}
