// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Regression snapshots of the web template JSON of seven templates. A golden guards against unintended change; it is not
/// evidence of correctness (the literal structure tests are). Regenerate with <c>IGNIXA_SDT_UPDATE_GOLDEN=1</c>.
/// </summary>
public class WebTemplateGoldenTests
{
    public static TheoryData<string, string> Goldens() => new()
    {
        { "Blood_Pressure", OptFixtures.BloodPressure },
        { "KDS_Laborbericht", OptFixtures.KdsLaborbericht },
        { "minimal_action", OptFixtures.MinimalAction },
        { "Test_all_types", OptFixtures.AllTypes },
        { "time_series", OptFixtures.TimeSeries },
        { "alternative_types", OptFixtures.AlternativeTypes },
        { "nested", "cnf/valid_templates/nested/nested.opt" },
    };

    [Theory]
    [MemberData(nameof(Goldens))]
    public void GivenTemplate_WhenGenerated_ThenTheIndentedJsonEqualsItsGolden(string name, string file)
    {
        var json = WebTemplateJson.Serialize(WebTemplateTrees.Generate(file), new WebTemplateJsonOptions { Indented = true });

        GoldenFiles.Compare(name, json).ShouldBeNull();
    }

    [Fact]
    public void GivenGoldenDirectory_WhenListed_ThenEveryGoldenHasATestAndEveryTestAGolden()
    {
        var golden = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Golden"), "*.wt.json")
            .Select(file => Path.GetFileName(file)[..^".wt.json".Length])
            .Order(StringComparer.Ordinal);

        golden.ShouldBe(Goldens().Select(row => (string)row[0]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void GivenGoldenFiles_WhenRead_ThenTheyAreLfTerminatedUtf8WithoutByteOrderMark()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Golden"), "*.wt.json"))
        {
            var bytes = File.ReadAllBytes(file);
            bytes.ShouldNotContain((byte)'\r', Path.GetFileName(file));
            bytes.Take(3).ShouldNotBe([(byte)0xEF, (byte)0xBB, (byte)0xBF]);
            bytes[^1].ShouldBe((byte)'\n');
        }
    }

    [Fact]
    public void GivenDifferingDocuments_WhenCompared_ThenTheFirstDifferingPathIsReported()
    {
        var expected = JsonNode.Parse("""{"tree":{"children":[{"id":"a"},{"id":"b","inputs":[{"type":"TEXT"}]}]}}""");
        var actual = JsonNode.Parse("""{"tree":{"children":[{"id":"a"},{"id":"b","inputs":[{"type":"CODED_TEXT"}]}]}}""");

        GoldenFiles.FirstDifference("$", expected, actual).ShouldBe("$.tree.children[1].inputs[0].type (golden \"TEXT\", generated \"CODED_TEXT\")");
    }

    [Fact]
    public void GivenAMissingMemberAndALongerArray_WhenCompared_ThenEachIsReportedAtItsPath()
    {
        FirstDifference("""{"a":{"b":1}}""", """{"a":{}}""").ShouldBe("$.a.b (missing; golden has 1)");
        FirstDifference("""{"a":{}}""", """{"a":{"c":2}}""").ShouldBe("$.a.c (unexpected; generated 2)");
        FirstDifference("""{"a":[1]}""", """{"a":[1,2]}""").ShouldBe("$.a (golden has 1 items, generated 2)");
    }

    private static string FirstDifference(string expected, string actual) =>
        GoldenFiles.FirstDifference("$", JsonNode.Parse(expected), JsonNode.Parse(actual));
}
