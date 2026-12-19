// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// Pins the README divergences that a captured EHRbase readback shows by refusal rather than by a canonical difference:
/// the capture with one more field is read, and the refusal is the documented one.
/// </summary>
public class CompositionDivergenceTests
{
    private const string Observation = "minimal_observation_1.composition.json-c4d53373";
    private const string Nested = "nested.en.v1__full.json-a6271859";

    [Theory]
    [InlineData("sdt-value-ordinal", Nested, "nesting/nested:0/nested:0/current_activity/ordinal|value|ordinal", "unknown-suffix", "/content[0]/items[0]/activities[0]/description/items[0]/value")]
    [InlineData("sdt-ctx-namespace", Observation, "ctx/namespace", "unknown-context", "/")]
    [InlineData("sdt-entry-territory", Observation, "minimal/minimal:0/territory|code", "unknown-key", "/content[0]")]
    [InlineData("sdt-context", Observation, "minimal/context/start_time", "duplicate-field", "/context/start_time")]
    [InlineData("sdt-root", Observation, "minimal_observation.en.v1/language|code", "unknown-root", "/")]
    public void GivenACaptureWithOneMoreField_WhenRead_ThenTheDocumentedRefusalNamesTheFieldAndNoValue(string divergence, string caseId, string key, string code, string path)
    {
        var oracleCase = CompositionOracleCases.Load(CompositionOracleCases.StackA).Single(c => c.Case == caseId);
        var wire = JsonNode.Parse(OptFixtures.Text(oracleCase.File(CompositionOracleFormat.Flat)))!.AsObject();
        int ordinal = wire.Count;
        wire[key] = key.EndsWith("ordinal", StringComparison.Ordinal) ? 1 : "2021-10-16T15:16:16.166-03:00";

        var read = CompositionOracleComparer.Read(oracleCase, CompositionOracleFormat.Flat, wire, CompositionOracleComparer.Options);

        read.IsSuccess.ShouldBeFalse(divergence);
        var issue = read.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Path, issue.FieldOrdinal).ShouldBe((code, path, ordinal), divergence);
        issue.Message.ShouldNotContain("2021");
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Oracle", "Sdt.README.md")).ShouldContain("\n- `" + divergence + "`:");
    }
}
