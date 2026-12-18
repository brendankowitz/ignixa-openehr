// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// Round trips every non-negative CNF canonical composition (design section 8, gate 1: 31 candidates) through both
/// shapes: canonical → FLAT → canonical and canonical → STRUCTURED → canonical, with canonical JSON equality.
/// </summary>
public partial class CnfRoundTripTests(ITestOutputHelper output)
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
        { "query/all_types.composition.json", "ok raw=9", "ok raw=9" },
        { "query/all_types_v2.composition.json", "ok raw=9", "ok raw=9" },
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
        { "query/minimal_instruction_1.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_instruction_2.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_instruction_3.composition.json", "ok raw=3", "ok raw=3" },
        { "query/minimal_instruction_4.composition.json", "ok raw=3", "ok raw=3" },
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

    /// <summary>
    /// Where each fixture needs fragments and why (design section 6 loss policy, decision 5): the FLAT keys of its
    /// fragments in document order, every index spelled <c>:i</c>, with their number and the reason each fragment shows
    /// (see <see cref="Reason"/>); STRUCTURED puts them at the same equivalent keys. <see langword="null"/>: the write is
    /// refused (pinned in <see cref="Outcomes"/>).
    /// </summary>
    public static TheoryData<string, string[]?> FragmentPins => new()
    {
        {
            "compositions/CANONICAL_JSON/cardinality_of_section__full.json",
            [
                "cardinality_of_section/_archetype_details|raw x1 rm-version",
                "cardinality_of_section/validation_section_test_0:i/_archetype_details|raw x1 rm-version",
                "cardinality_of_section/validation_section_test_1/_archetype_details|raw x1 rm-version",
                "cardinality_of_section/validation_section_test_2:i/_archetype_details|raw x1 rm-version",
                "cardinality_of_section/validation_section_test_3/_archetype_details|raw x1 rm-version",
                "cardinality_of_section/validation_section_test_4:i/_archetype_details|raw x3 rm-version",
                "cardinality_of_section/validation_section_test_5:i/_archetype_details|raw x3 rm-version",
                "cardinality_of_section/context/_participation:i|raw x2 mode-without-term-row",
                "cardinality_of_section/_uid|raw x1 version-like-uid",
            ]
        },
        { "compositions/CANONICAL_JSON/clinical_content_validation__full.json", null },
        {
            "compositions/CANONICAL_JSON/composition_evaluation_test__full.json",
            [
                "composition_evaluation_test/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_0/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_0/evaluation_0:i/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_0/evaluation_0:i/_other_participation:i|raw x2 mode-without-term-row",
                "composition_evaluation_test/section_1/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_1/evaluation_1/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_1/evaluation_1/_other_participation:i|raw x2 mode-without-term-row",
                "composition_evaluation_test/section_2/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_2/evaluation_2:i/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_2/evaluation_2:i/_other_participation:i|raw x2 mode-without-term-row",
                "composition_evaluation_test/section_3/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_3/evaluation_3/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_3/evaluation_3/_other_participation:i|raw x2 mode-without-term-row",
                "composition_evaluation_test/section_4/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_4/evaluation_4:i/_archetype_details|raw x3 rm-version",
                "composition_evaluation_test/section_4/evaluation_4:i/_other_participation:i|raw x6 mode-without-term-row",
                "composition_evaluation_test/section_5/_archetype_details|raw x1 rm-version",
                "composition_evaluation_test/section_5/evaluation_5:i/_archetype_details|raw x3 rm-version",
                "composition_evaluation_test/section_5/evaluation_5:i/_other_participation:i|raw x6 mode-without-term-row",
                "composition_evaluation_test/context/_participation:i|raw x2 mode-without-term-row",
                "composition_evaluation_test/_uid|raw x1 version-like-uid",
            ]
        },
        {
            "compositions/CANONICAL_JSON/nested.en.v1__full.json",
            [
                "nested.en.v1/_archetype_details|raw x1 rm-version",
                "nested.en.v1/nested:i/_archetype_details|raw x1 rm-version",
                "nested.en.v1/nested:i/nested:i/_archetype_details|raw x1 rm-version",
                "nested.en.v1/nested:i/nested:i/current_activity|raw x1 hidden-details",
                "nested.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json",
            [
                "nested.en.v1/_archetype_details|raw x1 rm-version",
                "nested.en.v1/nested:i/_archetype_details|raw x1 rm-version",
                "nested.en.v1/nested:i/nested:i/_archetype_details|raw x1 rm-version",
                "nested.en.v1/nested:i/nested:i/current_activity|raw x1 hidden-details",
                "nested.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "compositions/CANONICAL_JSON/persistent_minimal.en.v1__full.json",
            [
                "persistent_minimal.en.v1/_archetype_details|raw x1 rm-version",
                "persistent_minimal.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
            ]
        },
        {
            "compositions/CANONICAL_JSON/persistent_minimal.en.v1__full_without_links.json",
            [
                "persistent_minimal.en.v1/_archetype_details|raw x1 rm-version",
                "persistent_minimal.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
            ]
        },
        {
            "compositions/valid/minimal_evaluation_1.composition.json",
            [
                "minimal_evaluation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "data_load/minimal_action2_1.composition.json",
            [
                "minimal_action_2/_archetype_details|raw x1 rm-version",
                "minimal_action_2/minimal_2:i/_archetype_details|raw x1 rm-version",
                "minimal_action_2/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "data_load/minimal_action2_2.composition.json",
            [
                "minimal_action_2/_archetype_details|raw x1 rm-version",
                "minimal_action_2/minimal_2:i/_archetype_details|raw x1 rm-version",
                "minimal_action_2/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "data_load/minimal_action2_3.composition.json",
            [
                "minimal_action_2/_archetype_details|raw x1 rm-version",
                "minimal_action_2/minimal_2:i/_archetype_details|raw x1 rm-version",
                "minimal_action_2/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/all_types.composition.json",
            [
                "test_all_types.en.v1/_archetype_details|raw x1 rm-version",
                "test_all_types.en.v1/context/_participation:i|raw x1 mode-without-term-row",
                "test_all_types.en.v1/test_all_types:i/_archetype_details|raw x1 rm-version",
                "test_all_types.en.v1/test_all_types_1:i/_archetype_details|raw x1 rm-version",
                "test_all_types.en.v1/test_all_types_2:i/_archetype_details|raw x1 rm-version",
                "test_all_types.en.v1/test_all_types_2:i/section_2/section_3/test_all_types:i/_archetype_details|raw x1 rm-version",
                "test_all_types.en.v1/test_all_types_2:i/section_2/section_3/test_all_types_1:i/_archetype_details|raw x1 rm-version",
                "test_all_types.en.v1/test_all_types_2:i/section_2/section_3/test_all_types_1:i/test_all_types:i/_archetype_details|raw x1 rm-version",
                "test_all_types.en.v1/test_all_types_2:i/section_2/test_all_types:i/_archetype_details|raw x1 rm-version",
            ]
        },
        {
            "query/all_types_v2.composition.json",
            [
                "test_all_types_v2/_archetype_details|raw x1 rm-version",
                "test_all_types_v2/context/_participation:i|raw x1 mode-without-term-row",
                "test_all_types_v2/test_all_types:i/_archetype_details|raw x1 rm-version",
                "test_all_types_v2/test_all_types_1:i/_archetype_details|raw x1 rm-version",
                "test_all_types_v2/test_all_types_2:i/_archetype_details|raw x1 rm-version",
                "test_all_types_v2/test_all_types_2:i/section_2/section_3/test_all_types:i/_archetype_details|raw x1 rm-version",
                "test_all_types_v2/test_all_types_2:i/section_2/section_3/test_all_types_1:i/_archetype_details|raw x1 rm-version",
                "test_all_types_v2/test_all_types_2:i/section_2/section_3/test_all_types_1:i/test_all_types:i/_archetype_details|raw x1 rm-version",
                "test_all_types_v2/test_all_types_2:i/section_2/test_all_types:i/_archetype_details|raw x1 rm-version",
            ]
        },
        {
            "query/minimal_action2_1.composition.json",
            [
                "minimal_action_2/_archetype_details|raw x1 rm-version",
                "minimal_action_2/minimal_2:i/_archetype_details|raw x1 rm-version",
                "minimal_action_2/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_action2_2.composition.json",
            [
                "minimal_action_2/_archetype_details|raw x1 rm-version",
                "minimal_action_2/minimal_2:i/_archetype_details|raw x1 rm-version",
                "minimal_action_2/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_action2_3.composition.json",
            [
                "minimal_action_2/_archetype_details|raw x1 rm-version",
                "minimal_action_2/minimal_2:i/_archetype_details|raw x1 rm-version",
                "minimal_action_2/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_admin_1.composition.json",
            [
                "minimal_admin.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_admin.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_admin.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_admin_2.composition.json",
            [
                "minimal_admin.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_admin.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_admin.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_admin_3.composition.json",
            [
                "minimal_admin.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_admin.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_admin.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_evaluation_1.composition.json",
            [
                "minimal_evaluation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_evaluation_2.composition.json",
            [
                "minimal_evaluation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_evaluation_3.composition.json",
            [
                "minimal_evaluation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_evaluation_4.composition.json",
            [
                "minimal_evaluation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_evaluation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_instruction_1.composition.json",
            [
                "minimal_instruction.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_instruction_2.composition.json",
            [
                "minimal_instruction.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_instruction_3.composition.json",
            [
                "minimal_instruction.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_instruction_4.composition.json",
            [
                "minimal_instruction.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_instruction.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_observation_1.composition.json",
            [
                "minimal_observation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_observation_2.composition.json",
            [
                "minimal_observation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_observation_3.composition.json",
            [
                "minimal_observation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
        {
            "query/minimal_observation_4.composition.json",
            [
                "minimal_observation.en.v1/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/minimal:i/_archetype_details|raw x1 rm-version",
                "minimal_observation.en.v1/context/_participation:i|raw x1 mode-without-term-row",
            ]
        },
    };

    [Theory]
    [MemberData(nameof(FragmentPins))]
    public void GivenACnfComposition_WhenWritten_ThenItsFragmentsAreThePinnedKeysEachWithItsReason(string composition, string[]? fragments)
    {
        string opt = Manifest.Single(entry => entry.Composition == composition).Opt;

        Fragments(composition, opt, structured: false).ShouldBe(fragments);
        Fragments(composition, opt, structured: true).ShouldBe(fragments);
    }

    [Fact]
    public void GivenTheFragmentPins_ThenEveryCandidateIsPinned() =>
        FragmentPins.Select(row => (string)row[0]).ShouldBe(Manifest.Select(entry => entry.Composition), ignoreOrder: true);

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

    /// <summary>
    /// The fragments of a fixture written in one shape, in document order, each as its key (STRUCTURED: the equivalent
    /// FLAT key) with every index spelled <c>:i</c>, the number of them, and the reason the fields could not carry it;
    /// <see langword="null"/> when the write is refused.
    /// </summary>
    public static string[]? Fragments(string composition, string opt, bool structured)
    {
        WebTemplate template = Template("cnf/valid_templates/" + opt);
        string written;
        try
        {
            written = structured ? WriteStructured(template, Parse(Text("cnf-compositions/" + composition))) : WriteFlat(template, Parse(Text("cnf-compositions/" + composition)));
        }
        catch (SdtWriteException)
        {
            return null;
        }

        var fragments = new List<(string Key, JsonElement Value)>();
        using JsonDocument document = JsonDocument.Parse(written, new JsonDocumentOptions { MaxDepth = 512 });
        Collect(document.RootElement, null, structured, fragments);
        return [.. fragments
            .Select(fragment => (Key: IndexPattern().Replace(fragment.Key, ":i"), Reason: Reason(fragment.Key, fragment.Value)))
            .GroupBy(fragment => fragment.Key + " " + fragment.Reason)
            .Select(group => $"{group.First().Key} x{group.Count()} {group.First().Reason}")];
    }

    private static void Collect(JsonElement element, string? key, bool structured, List<(string Key, JsonElement Value)> fragments)
    {
        if (key is not null && key.EndsWith("|raw", StringComparison.Ordinal))
        {
            fragments.Add((key, element));
            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                Collect(item, key, structured, fragments);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                string child = key is null || !structured ? property.Name : property.Name.StartsWith('|') ? key + property.Name : key + "/" + property.Name;
                Collect(property.Value, child, structured, fragments);
            }
        }
    }

    /// <summary>
    /// Why a fragment carries what fields cannot (design section 6 loss policy), read from the fragment itself:
    /// <c>rm-version</c> archetype details of another RM release than the derived 1.1.0; <c>version-like-uid</c> a
    /// hierarchical id spelled like a version id; <c>mode-without-term-row</c> a participation mode whose display no
    /// caller terminology row resolves (these tests supply none); <c>hidden-details</c> an occurrence holding a collapsed
    /// archetype root whose details are not derived; anything else <c>unclassified</c>.
    /// </summary>
    private static string Reason(string key, JsonElement fragment)
    {
        bool OtherRelease(JsonElement details) => details.TryGetProperty("rm_version", out JsonElement version) && version.GetString() != "1.1.0";

        if (key.EndsWith("/_archetype_details|raw", StringComparison.Ordinal))
        {
            return OtherRelease(fragment) ? "rm-version" : "unclassified";
        }

        if (key.EndsWith("/_uid|raw", StringComparison.Ordinal))
        {
            return fragment.GetProperty("_type").GetString() == "HIER_OBJECT_ID" && fragment.GetProperty("value").GetString()!.Contains("::", StringComparison.Ordinal)
                ? "version-like-uid"
                : "unclassified";
        }

        if (ParticipationPattern().IsMatch(key))
        {
            return fragment.TryGetProperty("mode", out _) ? "mode-without-term-row" : "unclassified";
        }

        var pending = new Stack<JsonElement>(fragment.EnumerateObject().Select(property => property.Value));
        while (pending.TryPop(out JsonElement current))
        {
            if (current.ValueKind == JsonValueKind.Object)
            {
                if (current.TryGetProperty("archetype_details", out JsonElement details) && OtherRelease(details))
                {
                    return "hidden-details";
                }

                foreach (JsonProperty property in current.EnumerateObject())
                {
                    pending.Push(property.Value);
                }
            }
            else if (current.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in current.EnumerateArray())
                {
                    pending.Push(item);
                }
            }
        }

        return "unclassified";
    }

    [GeneratedRegex(":[0-9]+")]
    private static partial Regex IndexPattern();

    [GeneratedRegex("/_(other_)?participation:[0-9]+\\|raw$")]
    private static partial Regex ParticipationPattern();
}
