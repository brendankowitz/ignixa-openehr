// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>
/// A box cluster with one element per data value type the value descriptors cover (original MIT test content). Coded
/// values list local, openEHR and external codes; the merged element has a coded and a text alternative; the ordinal
/// lists two local rows and one external row. The quantity and ordinal intervals have bound nodes of their own; the
/// ordinal interval's bounds list rows of their own, local and external on the lower, external only on the upper.
/// </summary>
internal static class ValueBox
{
    public const string Root = "sdt_inline.v1/box/";

    private static readonly (string Code, string Name, string Value)[] Elements =
    [
        ("at0001", "Text", Complex("DV_TEXT", string.Empty, lower: 1)),
        ("at0002", "Coded", CodedText("local", "at0101", "at0102")),
        ("at0003", "Openehr coded", CodedText("openehr", "433", "434")),
        ("at0004", "External coded", CodedText("SNOMED-CT", "123", "456")),
        ("at0005", "Free coded", Complex("DV_CODED_TEXT", string.Empty, lower: 1)),
        ("at0006", "Merged", CodedText("local", "at0101", "at0102") + Complex("DV_TEXT", string.Empty, lower: 1)),
        ("at0007", "Quantity", Complex("DV_QUANTITY", string.Empty, lower: 1)),
        ("at0008", "Count", Complex("DV_COUNT", string.Empty, lower: 1)),
        ("at0009", "Ordinal", Ordinal(("local", "at0101", 1), ("local", "at0102", 2), ("SNOMED-CT", "999", 3))),
        ("at0010", "Proportion", Complex("DV_PROPORTION", string.Empty, lower: 1)),
        ("at0011", "Date", Complex("DV_DATE", string.Empty, lower: 1)),
        ("at0012", "Time", Complex("DV_TIME", string.Empty, lower: 1)),
        ("at0013", "Date time", Complex("DV_DATE_TIME", string.Empty, lower: 1)),
        ("at0014", "Duration", Complex("DV_DURATION", string.Empty, lower: 1)),
        ("at0015", "Identifier", Complex("DV_IDENTIFIER", string.Empty, lower: 1)),
        ("at0016", "Parsable", Complex("DV_PARSABLE", string.Empty, lower: 1)),
        ("at0017", "Multimedia", Complex("DV_MULTIMEDIA", string.Empty, lower: 1)),
        ("at0018", "Boolean", Complex("DV_BOOLEAN", string.Empty, lower: 1)),
        ("at0019", "Uri", Complex("DV_URI", string.Empty, lower: 1)),
        ("at0020", "Ehr uri", Complex("DV_EHR_URI", string.Empty, lower: 1)),
        ("at0021", "State", Complex("DV_STATE", string.Empty, lower: 1)),
        ("at0022", "Scale", Complex("DV_SCALE", string.Empty, lower: 1)),
        ("at0023", "Date interval", Complex("DV_INTERVAL&lt;DV_DATE&gt;", string.Empty, lower: 1)),
        ("at0024", "Free ordinal", Complex("DV_ORDINAL", string.Empty, lower: 1)),
        ("at0025", "Quantity interval", Complex(
            "DV_INTERVAL&lt;DV_QUANTITY&gt;",
            string.Empty,
            Single("lower", Complex("DV_QUANTITY", string.Empty, lower: 1)) + Single("upper", Complex("DV_QUANTITY", string.Empty, lower: 1)),
            lower: 1)),
        ("at0026", "Ordinal interval", Complex(
            "DV_INTERVAL&lt;DV_ORDINAL&gt;",
            string.Empty,
            Single("lower", Ordinal(("local", "at0101", 1), ("SNOMED-CT", "999", 3))) + Single("upper", Ordinal(("SNOMED-CT", "998", 4), ("LOINC", "LA1", 5))),
            lower: 1)),
    ];

    /// <summary>Gets the generated web template, with an openEHR rubric for code 433 only.</summary>
    public static WebTemplate Template { get; } = WebTemplateGenerator.Generate(
        OptFixtures.Parse(OptXml.Template(
            string.Concat(Elements.Select(element => Complex("ELEMENT", element.Code, Single("value", element.Value, 1, 1)))),
            Term("at0000", "Box") + string.Concat(Elements.Select(element => Term(element.Code, element.Name)))
                + Term("at0101", "First") + Term("at0102", "Second"))),
        new WebTemplateOptions { OpenEhrTermRubrics = new FakeRubrics(("433", "en", "event")) });

    private static string Ordinal(params (string Terminology, string Code, int Value)[] rows) =>
        $"""<children xsi:type="C_DV_ORDINAL"><rm_type_name>DV_ORDINAL</rm_type_name>{Occurrences(1, 1)}<node_id />"""
        + string.Concat(rows.Select(row => $"<list><value>{row.Value}</value><symbol><value /><defining_code><terminology_id><value>{row.Terminology}</value></terminology_id>"
            + $"<code_string>{row.Code}</code_string></defining_code></symbol></list>"))
        + "</children>";
}
