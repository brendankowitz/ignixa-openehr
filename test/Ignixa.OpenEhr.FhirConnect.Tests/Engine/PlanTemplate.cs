// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A tiny, self-authored OPT 1.4 for the FHIR → openEHR write plan. Its shape, all in English:
/// <code>
/// COMPOSITION (openEHR-EHR-COMPOSITION.plan_report.v1)
///   context: EVENT_CONTEXT / other_context[at0001] ITEM_TREE / items[at0002] ELEMENT 0..1 = DV_TEXT
///   content: OBSERVATION (openEHR-EHR-OBSERVATION.plan_test.v1) 0..1
///     data[at0001] HISTORY
///       events[at0002] EVENT (abstract) 0..*
///         data[at0003] ITEM_TREE / items:
///           [at0004] ELEMENT 0..1  = DV_QUANTITY (mm[Hg]) | DV_TEXT [at0090], or a declared null_flavour and null_reason
///           [at0005] ELEMENT 0..1  = DV_DATE_TIME
///           [openEHR-EHR-CLUSTER.plan_analyte.v1] filled slot 0..*, items 1..*:
///             [at0001] ELEMENT 0..1 = DV_QUANTITY (no units list)
///             [at0002] ELEMENT 0..1 = DV_TEXT
///             [at0003] ELEMENT 0..2 = DV_TEXT
///           [at0006] unfilled CLUSTER slot 0..*
/// </code>
/// No constraint declares <c>composer</c>, <c>context/start_time</c>, <c>origin</c> or an event's <c>time</c>: they
/// are RM attributes only. <c>at0073</c> is defined nowhere.
/// </summary>
internal static class PlanTemplate
{
    public const string TemplateId = "fhirconnect.plan.en.v1";
    public const string CompositionArchetype = "openEHR-EHR-COMPOSITION.plan_report.v1";
    public const string ObservationArchetype = "openEHR-EHR-OBSERVATION.plan_test.v1";
    public const string AnalyteArchetype = "openEHR-EHR-CLUSTER.plan_analyte.v1";

    public const string ContextNote = "/context/other_context[at0001]/items[at0002]";
    public const string Observation = "/content[" + ObservationArchetype + "]";
    public const string History = Observation + "/data[at0001]";
    public const string Event = History + "/events[at0002]";
    public const string Reading = Event + "/data[at0003]/items[at0004]";
    public const string Taken = Event + "/data[at0003]/items[at0005]";
    public const string Analyte = Event + "/data[at0003]/items[" + AnalyteArchetype + "]";
    public const string AnalyteValue = Analyte + "/items[at0001]";
    public const string AnalyteName = Analyte + "/items[at0002]";
    public const string AnalyteComment = Analyte + "/items[at0003]";
    public const string UnfilledSlot = Event + "/data[at0003]/items[at0006]";

    /// <summary>The id of <see cref="BoundedTemplate"/>.</summary>
    public const string BoundedTemplateId = "fhirconnect.plan_bounded.en.v1";
    public const string BoundedNote = "/context/other_context[at0001]/items[at0002]";
    public const string BoundedPairs = "/context/other_context[at0001]/items[at0004]";
    public const string BoundedPair = BoundedPairs + "/items[at0005]";
    public const string BoundedTwin = "/context/other_context[at0001]/items[at0006]";
    public const string BoundedChoice = "/context/other_context[at0001]/items[at0007]";
    public const string BoundedOption = BoundedChoice + "/items[at0008]";

    private static readonly Lazy<OperationalTemplate> Parsed = new(Parse);
    private static readonly Lazy<OperationalTemplate> ParsedBounded = new(ParseBounded);
    private static readonly Lazy<OperationalTemplate> ParsedBare = new(ParseBare);

    /// <summary>The id of <see cref="BareTemplate"/>.</summary>
    public const string BareTemplateId = "fhirconnect.plan_bare.en.v1";

    /// <summary>
    /// A third tiny OPT whose COMPOSITION constrains nothing, not even its context: a metadata-only composition is valid,
    /// and every context field resolves through the RM.
    /// </summary>
    public static OperationalTemplate BareTemplate => ParsedBare.Value;

    public static OperationalTemplate Template => Parsed.Value;

    /// <summary>
    /// A second tiny OPT with lower bounds: its EVENT_CONTEXT requires <c>health_care_facility</c> (1..1), and its
    /// other_context items hold a Note ELEMENT [at0002] 0..1 (DV_TEXT, which may carry term mappings) and a Pairs CLUSTER [at0004] 0..1 whose items
    /// need exactly two Pair ELEMENTs [at0005] 2..2 (DV_TEXT). A Twin ELEMENT [at0006] 0..1 has two indistinguishable
    /// DV_TEXT alternatives, so a DV_TEXT for it is ambiguous. A Choice CLUSTER [at0007] 0..1 constrains its items list
    /// with a single attribute: an Option ELEMENT [at0008] 0..1 and an anonymous ELEMENT 1..1, both DV_TEXT, so one
    /// Option is also a valid assignment for the anonymous constraint.
    /// </summary>
    public static OperationalTemplate BoundedTemplate => ParsedBounded.Value;

    private static OperationalTemplate Parse()
    {
        var analyte = Root("CLUSTER", AnalyteArchetype, Occurrences(0, null),
            [
                Multiple("items", 1, null,
                    Complex("ELEMENT", "at0001", Occurrences(0, 1), Single("value", Quantity(null))),
                    Complex("ELEMENT", "at0002", Occurrences(0, 1), Single("value", Leaf("DV_TEXT"))),
                    Complex("ELEMENT", "at0003", Occurrences(0, 2), Single("value", Leaf("DV_TEXT")))),
            ],
            Terms(("at0000", "Analyte"), ("at0001", "Result"), ("at0002", "Analyte name"), ("at0003", "Comment")));

        var observation = Root("OBSERVATION", ObservationArchetype, Occurrences(0, 1),
            [
                Single("data",
                    Complex("HISTORY", "at0001", Occurrences(1, 1),
                        Multiple("events", 0, null,
                            Complex("EVENT", "at0002", Occurrences(0, null),
                                Single("data",
                                    Complex("ITEM_TREE", "at0003", Occurrences(1, 1),
                                        Multiple("items", 0, null,
                                            Complex("ELEMENT", "at0004", Occurrences(0, 1),
                                                Single("value", Quantity("mm[Hg]"), Complex("DV_TEXT", "at0090", Occurrences(1, 1))), Single("null_flavour", Leaf("DV_CODED_TEXT")),
                                                Single("null_reason", Leaf("DV_TEXT"))),
                                            Complex("ELEMENT", "at0005", Occurrences(0, 1), Single("value", Leaf("DV_DATE_TIME"))),
                                            analyte,
                                            Slot("CLUSTER", "at0006")))))))),
            ],
            Terms(("at0000", "Plan test"), ("at0001", "History"), ("at0002", "Any event"), ("at0003", "Tree"),
                ("at0004", "Reading"), ("at0005", "Taken"), ("at0006", "Other details")));

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{TemplateId}</value></template_id>
              <concept>Plan report</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Single("context",
                    Complex("EVENT_CONTEXT", string.Empty, Occurrences(0, 1),
                        Single("other_context",
                            Complex("ITEM_TREE", "at0001", Occurrences(0, 1),
                                Multiple("items", 0, null,
                                    Complex("ELEMENT", "at0002", Occurrences(0, 1), Single("value", Leaf("DV_TEXT"))))))))}
                {Multiple("content", 0, null, observation)}
                <archetype_id><value>{CompositionArchetype}</value></archetype_id>
                {Terms(("at0000", "Plan report"), ("at0001", "Extension"), ("at0002", "Note"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }

    private static OperationalTemplate ParseBounded()
    {
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{BoundedTemplateId}</value></template_id>
              <concept>Plan bounds</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Single("context",
                    Complex("EVENT_CONTEXT", string.Empty, Occurrences(0, 1),
                        Required("health_care_facility", Complex("PARTY_IDENTIFIED", string.Empty, Occurrences(1, 1))),
                        Single("other_context",
                            Complex("ITEM_TREE", "at0001", Occurrences(0, 1),
                                Multiple("items", 0, null,
                                    Complex("ELEMENT", "at0002", Occurrences(0, 1),
                                        Single("value", Complex("DV_TEXT", string.Empty, Occurrences(1, 1),
                                            Multiple("mappings", 0, null, Complex("TERM_MAPPING", string.Empty, Occurrences(0, null)))))),
                                    Complex("ELEMENT", "at0006", Occurrences(0, 1), Single("value", Leaf("DV_TEXT"), Leaf("DV_TEXT"))),
                                    Complex("CLUSTER", "at0007", Occurrences(0, 1),
                                        Single("items",
                                            Complex("ELEMENT", "at0008", Occurrences(0, 1), Single("value", Leaf("DV_TEXT"))),
                                            Complex("ELEMENT", string.Empty, Occurrences(1, 1), Single("value", Leaf("DV_TEXT"))))),
                                    Complex("CLUSTER", "at0004", Occurrences(0, 1),
                                        Multiple("items", 0, null,
                                            Complex("ELEMENT", "at0005", Occurrences(2, 2), Single("value", Leaf("DV_TEXT"))))))))))}
                <archetype_id><value>openEHR-EHR-COMPOSITION.plan_bounds.v1</value></archetype_id>
                {Terms(("at0000", "Plan bounds"), ("at0001", "Extension"), ("at0002", "Note"), ("at0004", "Pairs"), ("at0005", "Pair"), ("at0006", "Twin"), ("at0007", "Choice"), ("at0008", "Option"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }

    private static OperationalTemplate ParseBare()
    {
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{BareTemplateId}</value></template_id>
              <concept>Plan bare</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                <archetype_id><value>openEHR-EHR-COMPOSITION.plan_bare.v1</value></archetype_id>
                {Terms(("at0000", "Plan bare"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }

    internal static string Required(string name, params string[] children) =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name>" +
        $"{Bounds("existence", 1, 1)}{string.Concat(children)}</attributes>";

    internal static string Single(string name, params string[] children) =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name>" +
        $"{Bounds("existence", 0, 1)}{string.Concat(children)}</attributes>";

    internal static string Multiple(string name, int lower, int? upper, params string[] children) =>
        $"<attributes xsi:type=\"C_MULTIPLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name>" +
        $"{Bounds("existence", 0, 1)}{string.Concat(children)}" +
        $"<cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique>{Bounds("interval", lower, upper)}</cardinality></attributes>";

    internal static string Complex(string rmType, string nodeId, string occurrences, params string[] attributes) =>
        $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name>{occurrences}" +
        $"<node_id>{nodeId}</node_id>{string.Concat(attributes)}</children>";

    internal static string Root(string rmType, string archetypeId, string occurrences, string[] attributes, string terms) =>
        $"<children xsi:type=\"C_ARCHETYPE_ROOT\"><rm_type_name>{rmType}</rm_type_name>{occurrences}" +
        $"<node_id>at0000</node_id>{string.Concat(attributes)}<archetype_id><value>{archetypeId}</value></archetype_id>{terms}</children>";

    internal static string Slot(string rmType, string nodeId) =>
        $"<children xsi:type=\"ARCHETYPE_SLOT\"><rm_type_name>{rmType}</rm_type_name>{Occurrences(0, null)}<node_id>{nodeId}</node_id></children>";

    internal static string Leaf(string rmType) => Complex(rmType, string.Empty, Occurrences(1, 1));

    internal static string Quantity(string? units) =>
        $"<children xsi:type=\"C_DV_QUANTITY\"><rm_type_name>DV_QUANTITY</rm_type_name>{Occurrences(1, 1)}<node_id></node_id>" +
        (units is null ? string.Empty : $"<list><units>{units}</units></list>") + "</children>";

    internal static string Terms(params (string Code, string Text)[] terms) =>
        string.Concat(terms.Select(term => $"<term_definitions code=\"{term.Code}\"><items id=\"text\">{term.Text}</items></term_definitions>"));

    internal static string Occurrences(int lower, int? upper) => Bounds("occurrences", lower, upper);

    internal static string Bounds(string element, int lower, int? upper) =>
        $"<{element}><lower_included>true</lower_included><upper_included>{(upper is null ? "false" : "true")}</upper_included>" +
        $"<lower_unbounded>false</lower_unbounded><upper_unbounded>{(upper is null ? "true" : "false")}</upper_unbounded>" +
        $"<lower>{lower}</lower>{(upper is null ? string.Empty : $"<upper>{upper}</upper>")}</{element}>";
}
