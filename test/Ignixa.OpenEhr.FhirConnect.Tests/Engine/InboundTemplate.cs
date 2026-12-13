// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A tiny, self-authored OPT 1.4 for the FHIR → openEHR walk. Its shape, all in English:
/// <code>
/// COMPOSITION (openEHR-EHR-COMPOSITION.inbound_report.v1)
///   context: EVENT_CONTEXT / other_context[at0001] ITEM_TREE / items:
///     [at0002] ELEMENT 0..1 = DV_TEXT (note);  [at0003] ELEMENT 0..* = DV_TEXT (remark)
///   content: OBSERVATION (openEHR-EHR-OBSERVATION.inbound_test.v1) 0..*
///     data[at0001] HISTORY
///       events[at0002] EVENT (abstract) 0..*
///         data[at0003] ITEM_TREE / items:
///           [at0004] ELEMENT 0..1 = DV_QUANTITY (mm[Hg]) (systolic), or a null flavour
///           [at0005] ELEMENT 0..1 = DV_QUANTITY (mm[Hg]) (diastolic)
///           [at0006] ELEMENT 0..1 = DV_CODED_TEXT, local at0010 | at0011 (status)
///           [at0007] ELEMENT 0..* = DV_TEXT (comment)
///           [at0008] ELEMENT 0..1 = DV_COUNT | DV_BOOLEAN (either)
///           [openEHR-EHR-CLUSTER.inbound_analyte.v1] filled slot 0..*, items:
///             [at0001] ELEMENT 0..1 = DV_QUANTITY (no units list) (result);  [at0002] ELEMENT 0..1 = DV_TEXT (name)
///       events[at0009] INTERVAL_EVENT 0..1 / data[at0003] ITEM_TREE / items [at0004] ELEMENT 0..1 = DV_TEXT
/// </code>
/// No constraint declares <c>composer</c>, <c>context/start_time</c>, a history's <c>origin</c> or an event's <c>time</c>.
/// </summary>
internal static class InboundTemplate
{
    public const string TemplateId = "fhirconnect.inbound.en.v1";
    public const string CompositionArchetype = "openEHR-EHR-COMPOSITION.inbound_report.v1";
    public const string ObservationArchetype = "openEHR-EHR-OBSERVATION.inbound_test.v1";
    public const string AnalyteArchetype = "openEHR-EHR-CLUSTER.inbound_analyte.v1";

    public const string Note = "/context/other_context[at0001]/items[at0002]";
    public const string Remark = "/context/other_context[at0001]/items[at0003]";
    public const string Observation = "/content[" + ObservationArchetype + "]";
    public const string History = Observation + "/data[at0001]";
    public const string Event = History + "/events[at0002]";
    public const string Items = Event + "/data[at0003]";
    public const string Systolic = Items + "/items[at0004]";
    public const string Diastolic = Items + "/items[at0005]";
    public const string Status = Items + "/items[at0006]";
    public const string Comment = Items + "/items[at0007]";
    public const string Either = Items + "/items[at0008]";
    public const string Analyte = Items + "/items[" + AnalyteArchetype + "]";
    public const string AnalyteResult = Analyte + "/items[at0001]";
    public const string AnalyteName = Analyte + "/items[at0002]";
    public const string Interval = History + "/events[at0009]";
    public const string IntervalItem = Interval + "/data[at0003]/items[at0004]";

    private static readonly Lazy<OperationalTemplate> Parsed = new(Parse);

    public static OperationalTemplate Template => Parsed.Value;

    private static OperationalTemplate Parse()
    {
        var analyte = Root("CLUSTER", AnalyteArchetype, Occurrences(0, null),
            [
                Multiple("items", 0, null,
                    Complex("ELEMENT", "at0001", Occurrences(0, 1), Single("value", Quantity(null))),
                    Complex("ELEMENT", "at0002", Occurrences(0, 1), Single("value", Leaf("DV_TEXT")))),
            ],
            Terms(("at0000", "Analyte"), ("at0001", "Result"), ("at0002", "Analyte name")));

        var coded = Complex("DV_CODED_TEXT", string.Empty, Occurrences(1, 1),
            Required("defining_code",
                $"<children xsi:type=\"C_CODE_PHRASE\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences(1, 1)}<node_id></node_id>"
                + "<terminology_id><value>local</value></terminology_id><code_list>at0010</code_list><code_list>at0011</code_list></children>"));

        var observation = Root("OBSERVATION", ObservationArchetype, Occurrences(0, null),
            [
                Single("data",
                    Complex("HISTORY", "at0001", Occurrences(1, 1),
                        Multiple("events", 0, null,
                            Complex("EVENT", "at0002", Occurrences(0, null),
                                Single("data",
                                    Complex("ITEM_TREE", "at0003", Occurrences(1, 1),
                                        Multiple("items", 0, null,
                                            Complex("ELEMENT", "at0004", Occurrences(0, 1), Single("value", Quantity("mm[Hg]")), Single("null_flavour", Leaf("DV_CODED_TEXT"))),
                                            Complex("ELEMENT", "at0005", Occurrences(0, 1), Single("value", Quantity("mm[Hg]"))),
                                            Complex("ELEMENT", "at0006", Occurrences(0, 1), Single("value", coded)),
                                            Complex("ELEMENT", "at0007", Occurrences(0, null), Single("value", Leaf("DV_TEXT"))),
                                            Complex("ELEMENT", "at0008", Occurrences(0, 1), Single("value", Leaf("DV_COUNT"), Leaf("DV_BOOLEAN"))),
                                            analyte)))),
                            Complex("INTERVAL_EVENT", "at0009", Occurrences(0, 1),
                                Single("data",
                                    Complex("ITEM_TREE", "at0003", Occurrences(1, 1),
                                        Multiple("items", 0, null,
                                            Complex("ELEMENT", "at0004", Occurrences(0, 1), Single("value", Leaf("DV_TEXT")))))))))),
            ],
            Terms(("at0000", "Inbound test"), ("at0001", "History"), ("at0002", "Any event"), ("at0003", "Tree"),
                ("at0004", "Systolic"), ("at0005", "Diastolic"), ("at0006", "Status"), ("at0007", "Comment"), ("at0008", "Either"),
                ("at0009", "Interval"), ("at0010", "Registered"), ("at0011", "Final")));

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{TemplateId}</value></template_id>
              <concept>Inbound report</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Single("context",
                    Complex("EVENT_CONTEXT", string.Empty, Occurrences(0, 1),
                        Single("other_context",
                            Complex("ITEM_TREE", "at0001", Occurrences(0, 1),
                                Multiple("items", 0, null,
                                    Complex("ELEMENT", "at0002", Occurrences(0, 1), Single("value", Leaf("DV_TEXT"))),
                                    Complex("ELEMENT", "at0003", Occurrences(0, null), Single("value", Leaf("DV_TEXT"))))))))}
                {Multiple("content", 0, null, observation)}
                <archetype_id><value>{CompositionArchetype}</value></archetype_id>
                {Terms(("at0000", "Inbound report"), ("at0001", "Extension"), ("at0002", "Note"), ("at0003", "Remark"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }
}
