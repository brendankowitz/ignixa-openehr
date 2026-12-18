// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>Routes through levels the web template removes, including context data and interval bounds below a value.</summary>
public class SdtStagingRouteTests
{
    private static readonly string[] ContextAndInterval =
    [
        "Root / COMPOSITION",
        "  Occurrence context EVENT_CONTEXT context",
        "    Level other_context[at0004] ITEM_SINGLE",
        "      Occurrence item[at0005] ELEMENT context_coded_text",
        "        Value value DV_CODED_TEXT",
        "          = |code \"at0006\"",
        "  Occurrence content[openEHR-EHR-EVALUATION.test_all_types.v1]:0 EVALUATION test_all_types_1",
        "    Level data[at0001] ITEM_TREE",
        "      Occurrence items[at0003] ELEMENT interval_count",
        "        Value value DV_INTERVAL<DV_COUNT>",
        "          = |lower_unbounded false",
        "          Occurrence lower DV_COUNT lower",
        "            = @ 1",
        "          Occurrence upper DV_COUNT upper",
        "            = @ 5",
    ];

    private static WebTemplate AllTypes => WebTemplateTrees.Generate(OptFixtures.AllTypes);

    [Fact]
    public void GivenContextDataAndIntervalBounds_WhenStagedFromFlat_ThenBoundsSitBelowTheIntervalValue() =>
        FlatLines(AllTypes, """
            {
              "test_all_types.en.v1/test_all_types_1:0/interval_count/upper": 5,
              "test_all_types.en.v1/context/context_coded_text|code": "at0006",
              "test_all_types.en.v1/test_all_types_1:0/interval_count|lower_unbounded": false,
              "test_all_types.en.v1/test_all_types_1:0/interval_count/lower": 1
            }
            """).ShouldBe(ContextAndInterval);

    [Fact]
    public void GivenContextDataAndIntervalBounds_WhenStagedFromStructured_ThenTheyStageLikeFlat() =>
        StructuredLines(AllTypes, """
            {
              "test_all_types.en.v1": {
                "test_all_types_1": [ { "interval_count": [ { "|lower_unbounded": false, "upper": [ 5 ], "lower": [ 1 ] } ] } ],
                "context": [ { "context_coded_text": [ { "|code": "at0006" } ] } ]
              }
            }
            """).ShouldBe(ContextAndInterval);

    [Fact]
    public void GivenThreeSameNamedRootSiblings_WhenTheEhrbaseSpellingIsUsed_ThenAmbiguousRoute() =>
        FlatRefusal(AllTypes, """{ "test_all_types/test_all_types2:0/uri": "http://x" }""")
            .ShouldBe(Issue("ambiguous-route", "Ambiguous template route.", "/", SdtIssueKind.Segment, (15, 17), 0));
}
