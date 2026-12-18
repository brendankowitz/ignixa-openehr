// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>Simplified Formats 4.4: the same data as FLAT and as STRUCTURED, adapted to the Blood Pressure template.</summary>
public class SdtStagingShapeTests
{
    internal const string BloodPressureFlat = """
        {
          "ctx/territory": "NZ",
          "ctx/language": "en",
          "blood_pressure/blood_pressure/any_event:1/systolic|magnitude": 125,
          "blood_pressure/blood_pressure/any_event:0/systolic|magnitude": 120,
          "blood_pressure/blood_pressure/any_event:0/systolic|unit": "mm[Hg]",
          "blood_pressure/blood_pressure/any_event:0/diastolic|magnitude": 80,
          "blood_pressure/blood_pressure/any_event:0/diastolic|unit": "mm[Hg]",
          "blood_pressure/blood_pressure/any_event:0/position|code": "at1000",
          "blood_pressure/blood_pressure/any_event:0/time": "2026-12-18T10:00:00Z",
          "blood_pressure/blood_pressure/any_event:1/systolic|unit": "mm[Hg]",
          "blood_pressure/blood_pressure/any_event:1/time": "2026-12-18T10:05:00Z",
          "blood_pressure/blood_pressure/location_of_measurement|other": "left wrist",
          "blood_pressure/context/start_time": "2026-12-18T10:00:00Z",
          "blood_pressure/context/setting|code": "238",
          "blood_pressure/composer|name": "Dr. Who",
          "blood_pressure/_uid": "8f1b::sys::1"
        }
        """;

    internal const string BloodPressureStructured = """
        {
          "ctx": { "language": "en", "territory": "NZ" },
          "blood_pressure": {
            "_uid": [ "8f1b::sys::1" ],
            "composer": [ { "|name": "Dr. Who" } ],
            "blood_pressure": [
              {
                "location_of_measurement": [ { "|other": "left wrist" } ],
                "any_event": [
                  {
                    "time": [ "2026-12-18T10:00:00Z" ],
                    "systolic": [ { "|magnitude": 120, "|unit": "mm[Hg]" } ],
                    "diastolic": [ { "|unit": "mm[Hg]", "|magnitude": 80 } ],
                    "position": [ { "|code": "at1000" } ]
                  },
                  {
                    "systolic": [ { "|magnitude": 125, "|unit": "mm[Hg]" } ],
                    "time": [ "2026-12-18T10:05:00Z" ]
                  }
                ]
              }
            ],
            "context": [ { "start_time": [ "2026-12-18T10:00:00Z" ], "setting": [ { "|code": "238" } ] } ]
          }
        }
        """;

    internal static readonly string[] BloodPressureStaged =
    [
        "Root / COMPOSITION",
        "  = uid \"8f1b::sys::1\"",
        "  Occurrence context EVENT_CONTEXT context",
        "    Occurrence start_time DV_DATE_TIME start_time",
        "      = @ \"2026-12-18T10:00:00Z\"",
        "    Occurrence setting DV_CODED_TEXT setting",
        "      = |code \"238\"",
        "  Occurrence content[openEHR-EHR-OBSERVATION.blood_pressure.v2] OBSERVATION blood_pressure",
        "    Level data[at0001] HISTORY",
        "      Occurrence events[at0006]:0 EVENT any_event",
        "        Level data[at0003] ITEM_TREE",
        "          Occurrence items[at0004] ELEMENT systolic",
        "            Value value DV_QUANTITY",
        "              = |magnitude 120",
        "              = |unit \"mm[Hg]\"",
        "          Occurrence items[at0005] ELEMENT diastolic",
        "            Value value DV_QUANTITY",
        "              = |magnitude 80",
        "              = |unit \"mm[Hg]\"",
        "        Level state[at0007] ITEM_TREE",
        "          Occurrence items[at0008] ELEMENT position",
        "            Value value DV_CODED_TEXT",
        "              = |code \"at1000\"",
        "        Occurrence time DV_DATE_TIME time",
        "          = @ \"2026-12-18T10:00:00Z\"",
        "      Occurrence events[at0006]:1 EVENT any_event",
        "        Level data[at0003] ITEM_TREE",
        "          Occurrence items[at0004] ELEMENT systolic",
        "            Value value DV_QUANTITY",
        "              = |magnitude 125",
        "              = |unit \"mm[Hg]\"",
        "        Occurrence time DV_DATE_TIME time",
        "          = @ \"2026-12-18T10:05:00Z\"",
        "    Level protocol[at0011] ITEM_TREE",
        "      Occurrence items[at0014] ELEMENT location_of_measurement",
        "        Value value DV_TEXT",
        "          = |other \"left wrist\"",
        "  Occurrence composer PARTY_PROXY composer",
        "    = |name \"Dr. Who\"",
        "ctx language \"en\"",
        "ctx territory \"NZ\"",
    ];

    private static WebTemplate BloodPressure => WebTemplateTrees.Generate(OptFixtures.BloodPressure);

    [Fact]
    public void GivenBloodPressureAsFlat_WhenStaged_ThenFieldsGroupByOccurrenceWithSharedHistoryEventAndItemTree() =>
        FlatLines(BloodPressure, BloodPressureFlat).ShouldBe(BloodPressureStaged);

    [Fact]
    public void GivenTheSameDataAsStructured_WhenStaged_ThenItStagesExactlyLikeFlat() =>
        StructuredLines(BloodPressure, BloodPressureStructured).ShouldBe(BloodPressureStaged);

    [Fact]
    public void GivenStructuredValueCarrierOfABareValue_WhenStaged_ThenItIsTheBareValue()
    {
        const string flat = """{ "blood_pressure/blood_pressure/any_event:0/time": "2026-12-18T10:00:00Z" }""";
        const string structured = """{ "blood_pressure": { "blood_pressure": [ { "any_event": [ { "time": [ { "|value": "2026-12-18T10:00:00Z" } ] } ] } ] } }""";

        StructuredLines(BloodPressure, structured).ShouldBe(FlatLines(BloodPressure, flat));
    }

    [Fact]
    public void GivenFlatValueSuffixOnABareCodec_WhenStaged_ThenTheSuffixIsKeptForTheDescriptorToRefuse() =>
        FlatLines(BloodPressure, """{ "blood_pressure/blood_pressure/any_event:0/time|value": "2026-12-18T10:00:00Z" }""")
            .ShouldContain("          = |value \"2026-12-18T10:00:00Z\"");

    [Fact]
    public void GivenTextValueSpelledBareAndAsValueSuffix_WhenStaged_ThenBothAreTheSameSlot()
    {
        const string json = """
            {
              "blood_pressure/blood_pressure/any_event:0/comment": "a",
              "blood_pressure/blood_pressure/any_event:0/comment|value": "a"
            }
            """;

        FlatRefusal(BloodPressure, json).ShouldBe(Issue("duplicate-field", "Field assigned twice.", "/content/data/events[0]/data/items/value", ordinal: 1));
    }
}
