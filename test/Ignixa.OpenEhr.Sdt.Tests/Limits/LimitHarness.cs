// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Oracle;
using Ignixa.OpenEhr.Sdt.Tests.Parsing;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// Reads whole documents through the public formats for the limit tests: EHRbase readback captures (compacted, so the
/// input bytes are the text's bytes) and their variants, with the oracle's caller terminology row and the fixed clock.
/// Every other limit stays at its (loose) default.
/// </summary>
internal static class LimitHarness
{
    public const string Observation = "minimal_observation_1.composition.json-c4d53373";
    public const string Nested = "nested.en.v1__full.json-a6271859";

    public static CompositionOracleCase Case(string caseId) =>
        CompositionOracleCases.Load(CompositionOracleCases.StackA).Single(oracleCase => oracleCase.Case == caseId);

    public static WebTemplate Template(CompositionOracleCase oracleCase) => CompositionHarness.Template(oracleCase.OptFile);

    /// <summary>The case's captured document in the shape, compact, after <paramref name="edit"/>.</summary>
    public static string Wire(CompositionOracleCase oracleCase, bool structured, Action<JsonObject>? edit = null)
    {
        JsonObject wire = JsonNode.Parse(OptFixtures.Text(oracleCase.File(structured ? CompositionOracleFormat.Structured : CompositionOracleFormat.Flat)))!.AsObject();
        edit?.Invoke(wire);
        return wire.ToJsonString();
    }

    /// <summary>The oracle options (terminology row) with <paramref name="configure"/> applied.</summary>
    public static SdtFormatOptions Options(Func<SdtFormatOptions, SdtFormatOptions>? configure = null) =>
        configure is null ? CompositionOracleComparer.Options : configure(CompositionOracleComparer.Options);

    public static SdtReadResult Read(CompositionOracleCase oracleCase, bool structured, string json, SdtFormatOptions options) =>
        Read(Template(oracleCase), structured, json, options);

    public static SdtReadResult Read(WebTemplate template, bool structured, string json, SdtFormatOptions options) =>
        structured ? CompositionHarness.ReadStructured(template, json, options) : CompositionHarness.ReadFlat(template, json, options);

    /// <summary>
    /// The smallest limit in [<paramref name="low"/>, <paramref name="high"/>] at which <paramref name="read"/> succeeds,
    /// found by bisection (reads are monotonic in each limit); every refusal met on the way must carry <paramref name="code"/>.
    /// </summary>
    public static int SmallestAccepted(Func<int, SdtReadResult> read, int low, int high, string code)
    {
        read(high).IsSuccess.ShouldBeTrue($"the read must succeed at {high}");
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            SdtReadResult result = read(middle);
            if (result.IsSuccess)
            {
                high = middle;
            }
            else
            {
                result.Issues.ShouldHaveSingleItem().Code.ShouldBe(code, $"refusal at {middle}");
                low = middle + 1;
            }
        }

        return low;
    }

    /// <summary>The fewest bytes <paramref name="action"/> allocated on this thread over five runs (warm it up first).</summary>
    public static long Allocated(Action action) => FlatKeyParserLimitTests.Allocated(action);
}
