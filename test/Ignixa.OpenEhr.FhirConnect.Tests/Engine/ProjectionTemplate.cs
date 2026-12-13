// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A tiny, self-authored OPT 1.4 for value projection (DECISION p11-value-projection). One OBSERVATION event's items:
/// <code>
/// [at0004] DV_QUANTITY, units row only (listed)       [at0005] DV_QUANTITY, row with units system and display (declared)
/// [at0006] DV_QUANTITY, no units list (unlisted)      [at0007] DV_TEXT, no attributes (plain)
/// [at0008] DV_TEXT declaring formatting (formatted)   [at0009] DV_CODED_TEXT, no attributes (coded)
/// [at0010] DV_CODED_TEXT declaring mappings 0..*, each a TERM_MAPPING without attributes (mapped)
/// [at0011] DV_PARAGRAPH, no attributes (paragraph)
/// [at0012] DV_CODED_TEXT declaring mappings 0..1, one TERM_MAPPING 0..1 without attributes (one mapping)
/// [at0013] DV_INTERVAL&lt;DV_QUANTITY&gt;, no attributes (range)   [at0014] the same, declaring both bounds as units-only quantities
/// [at0015] DV_QUANTITY declaring magnitude_status (compared)   [at0016] DV_IDENTIFIER, no attributes (identifier)
/// [at0017] DV_MULTIMEDIA, no attributes (media)
/// </code>
/// </summary>
internal static class ProjectionTemplate
{
    public const string TemplateId = "fhirconnect.projection.en.v1";
    public const string ObservationArchetype = "openEHR-EHR-OBSERVATION.projection_test.v1";
    public const string Items = "/content[" + ObservationArchetype + "]/data[at0001]/events[at0002]/data[at0003]";
    public const string Event = "/content[" + ObservationArchetype + "]/data[at0001]/events[at0002]";
    public const string History = "/content[" + ObservationArchetype + "]/data[at0001]";
    public const string Listed = Items + "/items[at0004]";
    public const string Declared = Items + "/items[at0005]";
    public const string Unlisted = Items + "/items[at0006]";
    public const string Plain = Items + "/items[at0007]";
    public const string Formatted = Items + "/items[at0008]";
    public const string Coded = Items + "/items[at0009]";
    public const string Mapped = Items + "/items[at0010]";
    public const string Paragraph = Items + "/items[at0011]";
    public const string OneMapping = Items + "/items[at0012]";
    public const string Range = Items + "/items[at0013]";
    public const string BoundedRange = Items + "/items[at0014]";
    public const string Compared = Items + "/items[at0015]";
    public const string Identifier = Items + "/items[at0016]";
    public const string Media = Items + "/items[at0017]";

    private static readonly Lazy<OperationalTemplate> Parsed = new(Parse);

    public static OperationalTemplate Template => Parsed.Value;

    private static OperationalTemplate Parse()
    {
        var declaredQuantity = "<children xsi:type=\"C_DV_QUANTITY\"><rm_type_name>DV_QUANTITY</rm_type_name>" + Occurrences(1, 1) + "<node_id></node_id>"
            + "<list><units>mm[Hg]</units><units_system>http://unitsofmeasure.org</units_system><units_display_name>mm[Hg]</units_display_name></list></children>";
        var formatted = Complex("DV_TEXT", string.Empty, Occurrences(1, 1), PlanTemplate.Single("formatting"));
        var mapped = Complex("DV_CODED_TEXT", string.Empty, Occurrences(1, 1), Multiple("mappings", 0, null, Complex("TERM_MAPPING", string.Empty, Occurrences(0, null))));
        var bounded = Complex("DV_INTERVAL&lt;DV_QUANTITY&gt;", string.Empty, Occurrences(1, 1), PlanTemplate.Single("lower", Quantity("mm[Hg]")), PlanTemplate.Single("upper", Quantity("mm[Hg]")));
        var compared = Complex("DV_QUANTITY", string.Empty, Occurrences(1, 1), PlanTemplate.Single("magnitude_status"));
        var single = Complex("DV_CODED_TEXT", string.Empty, Occurrences(1, 1), Multiple("mappings", 0, 1, Complex("TERM_MAPPING", string.Empty, Occurrences(0, 1))));

        var observation = Root("OBSERVATION", ObservationArchetype, Occurrences(0, null),
            [
                PlanTemplate.Single("data",
                    Complex("HISTORY", "at0001", Occurrences(1, 1),
                        Multiple("events", 0, null,
                            Complex("EVENT", "at0002", Occurrences(0, null),
                                PlanTemplate.Single("data",
                                    Complex("ITEM_TREE", "at0003", Occurrences(1, 1),
                                        Multiple("items", 0, null,
                                            Element("at0004", Quantity("mm[Hg]")),
                                            Element("at0005", declaredQuantity),
                                            Element("at0006", Quantity(null)),
                                            Element("at0007", Leaf("DV_TEXT")),
                                            Element("at0008", formatted),
                                            Element("at0009", Leaf("DV_CODED_TEXT")),
                                            Element("at0010", mapped),
                                            Element("at0011", Leaf("DV_PARAGRAPH")),
                                            Element("at0012", single),
                                            Element("at0013", Leaf("DV_INTERVAL&lt;DV_QUANTITY&gt;")),
                                            Element("at0014", bounded),
                                            Element("at0015", compared),
                                            Element("at0016", Leaf("DV_IDENTIFIER")),
                                            Element("at0017", Leaf("DV_MULTIMEDIA"))))))))),
            ],
            Terms(("at0000", "Projection test"), ("at0001", "History"), ("at0002", "Any event"), ("at0003", "Tree"), ("at0004", "Listed"),
                ("at0005", "Declared"), ("at0006", "Unlisted"), ("at0007", "Plain"), ("at0008", "Formatted"), ("at0009", "Coded"), ("at0010", "Mapped"),
                ("at0011", "Paragraph"), ("at0012", "One mapping"), ("at0013", "Range"), ("at0014", "Bounded range"), ("at0015", "Compared"), ("at0016", "Identifier"), ("at0017", "Media")));

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{TemplateId}</value></template_id>
              <concept>Projection report</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Multiple("content", 0, null, observation)}
                <archetype_id><value>openEHR-EHR-COMPOSITION.projection_report.v1</value></archetype_id>
                {Terms(("at0000", "Projection report"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }

    private static string Element(string nodeId, string value) => Complex("ELEMENT", nodeId, Occurrences(0, 1), PlanTemplate.Single("value", value));
}
