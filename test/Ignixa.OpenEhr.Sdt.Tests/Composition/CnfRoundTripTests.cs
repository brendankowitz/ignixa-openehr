// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Xunit.Abstractions;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// Round trips every non-negative CNF canonical composition (design section 8, gate 1: 31 candidates) through both
/// shapes: canonical → FLAT → canonical and canonical → STRUCTURED → canonical, with canonical JSON equality.
/// </summary>
public class CnfRoundTripTests(ITestOutputHelper output)
{
    /// <summary>The 31 candidates, each paired with its OPT by template id (duplicate ids: the plain, not the variant, OPT).</summary>
    public static readonly (string Composition, string Opt)[] Manifest =
    [
        ("compositions/CANONICAL_JSON/cardinality_of_section__full.json", "validation/cardinality_of_section.opt"),
        ("compositions/CANONICAL_JSON/clinical_content_validation__full.json", "validation/clinical_content_validation.opt"),
        ("compositions/CANONICAL_JSON/composition_evaluation_test__full.json", "validation/composition_evaluation_test.opt"),
        ("compositions/CANONICAL_JSON/nested.en.v1__full.json", "nested/nested.opt"),
        ("compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json", "nested/nested.opt"),
        ("compositions/CANONICAL_JSON/persistent_minimal.en.v1__full.json", "minimal_persistent/persistent_minimal.opt"),
        ("compositions/CANONICAL_JSON/persistent_minimal.en.v1__full_without_links.json", "minimal_persistent/persistent_minimal.opt"),
        ("compositions/valid/minimal_evaluation_1.composition.json", "minimal/minimal_evaluation.opt"),
        ("data_load/minimal_action2_1.composition.json", "minimal/minimal_action_2.opt"),
        ("data_load/minimal_action2_2.composition.json", "minimal/minimal_action_2.opt"),
        ("data_load/minimal_action2_3.composition.json", "minimal/minimal_action_2.opt"),
        ("query/all_types.composition.json", "all_types/Test_all_types.opt"),
        ("query/all_types_v2.composition.json", "all_types/Test_all_types_v2.opt"),
        ("query/minimal_action2_1.composition.json", "minimal/minimal_action_2.opt"),
        ("query/minimal_action2_2.composition.json", "minimal/minimal_action_2.opt"),
        ("query/minimal_action2_3.composition.json", "minimal/minimal_action_2.opt"),
        ("query/minimal_admin_1.composition.json", "minimal/minimal_admin.opt"),
        ("query/minimal_admin_2.composition.json", "minimal/minimal_admin.opt"),
        ("query/minimal_admin_3.composition.json", "minimal/minimal_admin.opt"),
        ("query/minimal_evaluation_1.composition.json", "minimal/minimal_evaluation.opt"),
        ("query/minimal_evaluation_2.composition.json", "minimal/minimal_evaluation.opt"),
        ("query/minimal_evaluation_3.composition.json", "minimal/minimal_evaluation.opt"),
        ("query/minimal_evaluation_4.composition.json", "minimal/minimal_evaluation.opt"),
        ("query/minimal_instruction_1.composition.json", "minimal/minimal_instruction.opt"),
        ("query/minimal_instruction_2.composition.json", "minimal/minimal_instruction.opt"),
        ("query/minimal_instruction_3.composition.json", "minimal/minimal_instruction.opt"),
        ("query/minimal_instruction_4.composition.json", "minimal/minimal_instruction.opt"),
        ("query/minimal_observation_1.composition.json", "minimal/minimal_observation.opt"),
        ("query/minimal_observation_2.composition.json", "minimal/minimal_observation.opt"),
        ("query/minimal_observation_3.composition.json", "minimal/minimal_observation.opt"),
        ("query/minimal_observation_4.composition.json", "minimal/minimal_observation.opt"),
    ];

    /// <summary>The expected outcome per fixture and shape: <c>ok raw=N</c> (canonical equality with N fragments) or the exact refusal.</summary>
    public static TheoryData<string, string, string> Outcomes => new()
    {
        { "compositions/CANONICAL_JSON/cardinality_of_section__full.json", "ok raw=14", "ok raw=14" },
        // The fixture's fourth entry has no legal template route (pinned in TemplateValidatorTests as a fixture defect, m1-12b).
        { "compositions/CANONICAL_JSON/clinical_content_validation__full.json", "write unrepresentable /content[3]", "write unrepresentable /content[3]" },
        { "compositions/CANONICAL_JSON/composition_evaluation_test__full.json", "ok raw=40", "ok raw=40" },
        { "compositions/CANONICAL_JSON/nested.en.v1__full.json", "ok raw=5", "ok raw=5" },
        { "compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json", "ok raw=5", "ok raw=5" },
        { "compositions/CANONICAL_JSON/persistent_minimal.en.v1__full.json", "ok raw=2", "ok raw=2" },
        { "compositions/CANONICAL_JSON/persistent_minimal.en.v1__full_without_links.json", "ok raw=2", "ok raw=2" },
        { "compositions/valid/minimal_evaluation_1.composition.json", "ok raw=3", "ok raw=3" },
        { "data_load/minimal_action2_1.composition.json", "ok raw=3", "ok raw=3" },
        { "data_load/minimal_action2_2.composition.json", "ok raw=3", "ok raw=3" },
        { "data_load/minimal_action2_3.composition.json", "ok raw=3", "ok raw=3" },
        { "query/all_types.composition.json", "ok raw=10", "ok raw=10" },
        { "query/all_types_v2.composition.json", "ok raw=10", "ok raw=10" },
        { "query/minimal_action2_1.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_action2_2.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_action2_3.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_admin_1.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_admin_2.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_admin_3.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_evaluation_1.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_evaluation_2.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_evaluation_3.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_evaluation_4.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_instruction_1.composition.json", "ok raw=4", "ok raw=4" },
        { "query/minimal_instruction_2.composition.json", "ok raw=4", "ok raw=4" },
        { "query/minimal_instruction_3.composition.json", "ok raw=4", "ok raw=4" },
        { "query/minimal_instruction_4.composition.json", "ok raw=4", "ok raw=4" },
        { "query/minimal_observation_1.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_observation_2.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_observation_3.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_observation_4.composition.json", "ok raw=3", "ok raw=3" },
    };

    [Fact]
    public void GivenTheManifest_ThenItHas31CandidatesEachWithAnOutcome() =>
        Outcomes.Select(row => (string)row[0]).ShouldBe(Manifest.Select(entry => entry.Composition), ignoreOrder: true);

    [Theory]
    [MemberData(nameof(Outcomes))]
    public void GivenACnfComposition_WhenRoundTrippedThroughFlatAndStructured_ThenCanonicalJsonIsEqualOrTheRefusalIsPinned(string composition, string flat, string structured)
    {
        string opt = Manifest.Single(entry => entry.Composition == composition).Opt;

        string[] actual = [RoundTrip(composition, opt, structured: false), RoundTrip(composition, opt, structured: true)];

        output.WriteLine($"{composition} | FLAT {actual[0]} | STRUCTURED {actual[1]}");
        actual.ShouldBe([flat, structured]);
    }
    /// <summary>Round trips one fixture in one shape: <c>ok</c> with the number of fragments, or the refusal's code and path.</summary>
    public static string RoundTrip(string composition, string opt, bool structured)
    {
        WebTemplate template = Template("cnf/valid_templates/" + opt);
        string canonical = Text("cnf-compositions/" + composition);
        Rm.Composition source = Parse(canonical);
        string written;
        try
        {
            written = structured ? WriteStructured(template, source) : WriteFlat(template, source);
        }
        catch (SdtWriteException refusal)
        {
            return $"write {refusal.Issue.Code} {refusal.Issue.Path}";
        }

        SdtReadResult read = structured ? ReadStructured(template, written) : ReadFlat(template, written);
        if (!read.IsSuccess)
        {
            return $"read {read.Issues[0].Code} {read.Issues[0].Path} {read.Issues[0].FieldOrdinal}";
        }

        int fragments = CountRaw(written);
        return Canonical(read.Composition) == Canonical(source) ? $"ok raw={fragments}" : "unequal";
    }

    private static int CountRaw(string json)
    {
        int count = 0;
        for (int index = json.IndexOf("|raw\"", StringComparison.Ordinal); index >= 0; index = json.IndexOf("|raw\"", index + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
