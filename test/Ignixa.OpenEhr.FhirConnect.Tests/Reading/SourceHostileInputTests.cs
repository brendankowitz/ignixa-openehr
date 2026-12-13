// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The hostile-input bar of the source reader: no supplied text reaches an issue (paths are schema names and indices,
/// messages are fixed), nothing throws outside the contract, and repeated reads of the same input agree exactly.
/// </summary>
public class SourceHostileInputTests
{
    private const string Marker = "MARKER7f3c";

    private static readonly string[] Sources =
    [
        """{"resourceType":"MARKER7f3c","status":"final"}""",
        """{"MARKER7f3c":1,"resourceType":"Observation"}""",
        """{"resourceType":"Observation","MARKER7f3c":1,"valueMARKER7f3c":"x","_MARKER7f3c":{},"status":"final"}""",
        """{"resourceType":"Observation","code":"MARKER7f3c","valueString":"MARKER7f3c","valueQuantity":{"value":1},"category":[{"text":"MARKER7f3c"},null]}""",
        """{"resourceType":"Observation","code":{"MARKER7f3c":1,"MARKER7f3c":2},"status":"final"}""",
        """{"resourceType":"Observation","id":"MARKER7f3c id","status":"final"}""",
        """{"resourceType":"Observation","meta":{"versionId":"MARKER7f3c!","MARKER7f3c":1},"status":"final"}""",
        """{"resourceType":"Observation","effectiveDateTime":"MARKER7f3c","status":"\ud800MARKER7f3c","valueQuantity":{"value":"MARKER7f3c"}}""",
        """{"resourceType":"Observation","contained":[{"resourceType":"MARKER7f3c","id":"MARKER7f3c"}],"status":"final"}""",
        """
        {"resourceType":"Bundle","type":"collection","entry":[
          {"fullUrl":"https://x.example/fhir/Patient/MARKER7f3c/_history/1","resource":{"resourceType":"Patient","id":"a"}},
          {"fullUrl":"MARKER7f3c not a uri","resource":{"resourceType":"Patient","id":"b"}},
          {"fullUrl":"https://x.example/fhir/Patient/MARKER7f3c","resource":{"resourceType":"Patient","id":"c"}},
          {"fullUrl":"urn:uuid:MARKER7f3c","resource":{"resourceType":"Patient","id":"d"}},
          {"resource":{"resourceType":"MARKER7f3c","id":"MARKER7f3c"}},
          {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/MARKER7f3c"},
            "focus":[{"reference":"#MARKER7f3c"},{"reference":"MARKER7f3c?x=MARKER7f3c"},{"reference":"urn:uuid:MARKER7f3c"},
                     {"reference":"https://x.example/fhir/Patient/MARKER7f3c/_history/MARKER7f3c"},{"identifier":{"value":"MARKER7f3c"}},
                     {"reference":"Patient/a","type":"MARKER7f3c"}],
            "hasMember":[{"reference":"Observation/MARKER7f3c"}]}}]}
        """,
        """
        {"resourceType":"Bundle","type":"collection","entry":[
          {"resource":{"resourceType":"Observation","status":"final","subject":{"identifier":{"system":"http://MARKER7f3c","value":"MARKER7f3c1"}}}},
          {"resource":{"resourceType":"Observation","status":"final","subject":{"identifier":{"system":"http://MARKER7f3c","value":"MARKER7f3c2"}}}}]}
        """,
        """
        {"resourceType":"Bundle","type":"collection","entry":[
          {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient?identifier=http://x|MARKER7f3c1"}}},
          {"resource":{"resourceType":"Condition","subject":{"reference":"Patient?identifier=http://x|MARKER7f3c2"}}}]}
        """,
        """{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","id":"e","id":"MARKER7f3c"}},{"resource":{"resourceType":"Observation","status":"final","focus":[{"reference":"Patient/MARKER7f3c"}]}}]}""",
        """{"resourceType":"Patient","name":[{"given":["MARKER7f3c","MARKER7f3c"],"_given":[{"MARKER7f3c":1}]}]}""",
        """{"resourceType":"Patient","MARKER7f3c":""" + new string('[', 80) + new string(']', 80) + "}",
        """{"resourceType":"Patient","name":[{"text":"MARKER7f3c""" + new string('a', 4 * 1024 * 1024) + "\"}]}",
        """{"resourceType":"Patient","name":[{"given":[""" + string.Join(",", Enumerable.Repeat($"\"{Marker}\"", 70_000)) + "]}]}",
    ];

    public static TheoryData<int> HostileSources() => [.. Enumerable.Range(0, Sources.Length)];

    [Theory]
    [MemberData(nameof(HostileSources))]
    public void GivenAMarkerInEverySuppliedPosition_WhenReadAndResolved_ThenNoIssueContainsIt(int index)
    {
        var source = SourceFixture.Read(Sources[index]);
        Exercise(source);

        source.Issues.ShouldNotBeEmpty();
        foreach (var issue in source.Issues)
        {
            string?[] texts = [issue.Message, issue.FhirPath, issue.File, issue.Pointer, issue.MappingName, issue.OpenEhrPath, issue.FeatureId];
            texts.ShouldAllBe(text => text == null || !text.Contains(Marker, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void GivenClrValuesWithoutAFaithfulJsonForm_WhenRead_ThenNothingThrowsAndNothingIsRead()
    {
        var source = SourceFixture.Read(new JsonObject { ["resourceType"] = "Observation", ["valueQuantity"] = new JsonObject { ["value"] = double.NaN } });

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Resource")]);
    }

    [Fact]
    public void GivenAnOpaqueClrValueWhoseSerializerThrows_WhenRead_ThenItIsRefusedWithoutRunningTheSerializer()
    {
        var json = new JsonObject
        {
            ["resourceType"] = "Observation",
            ["status"] = "final",
            ["note"] = new JsonArray(new JsonObject { ["text"] = JsonValue.Create(new Opaque(), Throwing<Opaque>()) }),
        };

        var source = SourceFixture.Read(json);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Resource")]);
    }

    [Fact]
    public void GivenClrScalarsWithThrowingSerializers_WhenRead_ThenTheirValuesAreReadWithoutRunningTheSerializers()
    {
        var json = new JsonObject
        {
            ["resourceType"] = JsonValue.Create("Observation", Throwing<string>()),
            ["status"] = JsonValue.Create("final", Throwing<string>()),
            ["valueQuantity"] = new JsonObject { ["value"] = JsonValue.Create(1.5, Throwing<double>()) },
        };

        var source = SourceFixture.Read(json);

        source.Issues.ShouldBeEmpty();
        source.Select("status", source.Entries[0].Element).Values().ShouldBe(["final"]);
        source.ValueOf(source.Select("value.value", source.Entries[0].Element).ShouldHaveSingleItem())!.Value.ToJsonString().ShouldBe("1.5");
    }

    [Theory]
    [MemberData(nameof(OpaqueScalars))]
    public void GivenAClrValueThatIsNotAJsonScalar_WhenRead_ThenTheSourceIsRefused(JsonNode value)
    {
        var source = SourceFixture.Read(new JsonObject { ["resourceType"] = "Observation", ["status"] = "final", ["issued"] = value });

        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Resource")]);
    }

    public static TheoryData<JsonNode> OpaqueScalars() =>
    [
        JsonValue.Create(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero)),
        JsonValue.Create(Guid.Empty),
        JsonValue.Create('x'),
    ];

    private static JsonTypeInfo<T> Throwing<T>() =>
        (JsonTypeInfo<T>)new JsonSerializerOptions { Converters = { new ThrowingConverter<T>() }, TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo(typeof(T));

    private sealed class Opaque;

    private sealed class ThrowingConverter<T> : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new FormatException("caller code");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => throw new FormatException("caller code");
    }

    [Fact]
    public void GivenAProgrammaticLoneSurrogate_WhenRead_ThenOnlyItsElementIsNotRead()
    {
        var source = SourceFixture.Read(new JsonObject { ["resourceType"] = "Observation", ["status"] = "final", ["valueString"] = "\ud800" });

        source.Select("value", source.Entries[0].Element).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Observation.value")]);
    }

    [Theory]
    [MemberData(nameof(HostileSources))]
    public void GivenTheSameInput_WhenReadRepeatedly_ThenTheIssuesAndReadsAgreeExactly(int index)
    {
        var json = Sources[index];
        var parsed = SourceFixture.Parse(json);
        var first = Exercise(SourceFixture.Read(parsed));
        var again = Exercise(SourceFixture.Read(parsed));
        var fresh = Exercise(SourceFixture.Read(json));

        again.ShouldBe(first);
        fresh.ShouldBe(first);
    }

    [Fact]
    public void GivenAnMiiBundle_WhenReadRepeatedly_ThenEveryReadAgreesExactly()
    {
        var json = File.ReadAllText(RepoRoot.Combine("vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/input/DiagnosticReport-mii-exa-test-data-patient-3-labreport-1.json"));

        var first = Exercise(SourceFixture.Read(json));

        Exercise(SourceFixture.Read(json)).ShouldBe(first);
        first.ShouldContain(line => line.StartsWith("result.resolve().value", StringComparison.Ordinal));
    }

    // Runs reads that reach every kind of issue the reader reports, and returns a transcript of them.
    private static List<string> Exercise(FhirSource source)
    {
        List<string> transcript = [.. source.Entries.Select(entry => $"entry {entry.Ordinal} {entry.ResourceType} {entry.ViewPath}")];
        foreach (var entry in source.Entries)
        {
            foreach (var expression in (string[])["subject.resolve()", "focus.resolve()", "hasMember.resolve()", "result.resolve().value", "specimen.resolve()", "value", "status", "name.given"])
            {
                var matches = source.TrySelect(expression, entry.Element) ?? [];
                transcript.AddRange(matches.Select(match => $"{expression} {match.Element.Location} {source.ValueOf(match)?.Value.ToJsonString()}"));
            }
        }

        transcript.AddRange(source.Issues.Select(issue => $"{issue.Severity} {issue.Code} {issue.FhirPath} {issue.Message}"));
        transcript.Add(source.Fidelity.ToString());
        return transcript;
    }

    [Fact]
    public void GivenAWideArrayWithAlmostNoWorkLeft_WhenItsFragmentIsCopied_ThenTheCopyIsRefusedBeforeTheArraysChildrenAreQueued()
    {
        // 20,000 codings: queuing them before charging would allocate a work stack of about half a megabyte.
        var codings = string.Join(",", Enumerable.Repeat("""{"code":"c"}""", 20_000));
        var source = SourceFixture.Read($$$"""{"resourceType":"Observation","status":"final","code":{"coding":[{{{codings}}}]}}""");
        var code = source.Select("code", source.Entries[0].Element).ShouldHaveSingleItem();
        source.TrySpend(SourceLimits.MaxWork - 1_000, null, SourceFixture.Origin).ShouldBeTrue();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var value = source.ValueOf(code, SourceFixture.Origin);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        value.ShouldBeNull();
        allocated.ShouldBeLessThan(64 * 1024);
        source.Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.MappingLimit);
    }
}