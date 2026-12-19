// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// Small in-memory templates for example tests (original MIT test content): a composition whose content requires one
/// archetype root, and the value and structure constraints a single test needs.
/// </summary>
internal static class ExampleOpt
{
    public const string EntryId = "openEHR-EHR-ADMIN_ENTRY.sdt_example.v1";

    /// <summary>The web template of a composition whose content requires <paramref name="root"/> (see <see cref="Required"/>).</summary>
    public static WebTemplate Template(string root, WebTemplateOptions? options = null) =>
        WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(root)), options);

    /// <summary>
    /// An admin entry that must occur, whose data item tree (<c>at0900</c>) holds <paramref name="items"/> within the
    /// cardinality given.
    /// </summary>
    public static string Entry(string items, string terms = "", int lower = 0, int? upper = null) =>
        Required(Root("ADMIN_ENTRY", EntryId, Single("data", Complex("ITEM_TREE", "at0900", Multiple("items", items, lower, upper), lower: 1), 1, 1), terms + Term("at0900", "Tree")));

    /// <summary>Makes the first object of <paramref name="xml"/> occur exactly once.</summary>
    public static string Required(string xml)
    {
        string optional = Occurrences(0, 1);
        int at = xml.IndexOf(optional, StringComparison.Ordinal);
        return xml[..at] + Occurrences(1, 1) + xml[(at + optional.Length)..];
    }

    /// <summary>An element occurring <paramref name="lower"/>..<paramref name="upper"/> times whose value is <paramref name="value"/>.</summary>
    public static string Item(string nodeId, string value, int lower = 1, int? upper = 1) =>
        Complex("ELEMENT", nodeId, Single("value", value), lower, upper);

    /// <summary>A primitive object of <paramref name="rmType"/> with the C_PRIMITIVE <paramref name="item"/>.</summary>
    public static string Primitive(string rmType, string item) =>
        $"""<children xsi:type="C_PRIMITIVE_OBJECT"><rm_type_name>{rmType}</rm_type_name>{Occurrences(1, 1)}<node_id />{item}</children>""";

    /// <summary>A data value whose <paramref name="attribute"/> holds the primitive <paramref name="item"/>.</summary>
    public static string Value(string rmType, string attribute, string primitiveType, string item) =>
        Complex(rmType, string.Empty, Single(attribute, Primitive(primitiveType, item), 1, 1), lower: 1);

    /// <summary>A real or integer interval element with the given text bounds (null for unbounded).</summary>
    public static string Range(string element, string? lower, bool lowerIncluded, string? upper, bool upperIncluded) =>
        $"<{element}><lower_included>{Flag(lower is not null && lowerIncluded)}</lower_included><upper_included>{Flag(upper is not null && upperIncluded)}</upper_included>"
        + $"<lower_unbounded>{Flag(lower is null)}</lower_unbounded><upper_unbounded>{Flag(upper is null)}</upper_unbounded>"
        + (lower is null ? string.Empty : $"<lower>{lower}</lower>") + (upper is null ? string.Empty : $"<upper>{upper}</upper>") + $"</{element}>";

    /// <summary>A count whose magnitude lies in <paramref name="range"/>.</summary>
    public static string Count(string range) => Value("DV_COUNT", "magnitude", "INTEGER", $"""<item xsi:type="C_INTEGER">{range}</item>""");

    /// <summary>A date time with an optional pattern and range.</summary>
    public static string DateTime(string? pattern, string range = "") =>
        Value("DV_DATE_TIME", "value", "DATE_TIME", $"""<item xsi:type="C_DATE_TIME">{(pattern is null ? string.Empty : $"<pattern>{pattern}</pattern>")}{range}</item>""");

    /// <summary>A time with an optional pattern and range.</summary>
    public static string Time(string? pattern, string range = "") =>
        Value("DV_TIME", "value", "TIME", $"""<item xsi:type="C_TIME">{(pattern is null ? string.Empty : $"<pattern>{pattern}</pattern>")}{range}</item>""");

    /// <summary>A date with an optional pattern and range.</summary>
    public static string Date(string? pattern, string range = "") =>
        Value("DV_DATE", "value", "DATE", $"""<item xsi:type="C_DATE">{(pattern is null ? string.Empty : $"<pattern>{pattern}</pattern>")}{range}</item>""");

    /// <summary>A text whose value must match <paramref name="pattern"/>.</summary>
    public static string PatternText(string pattern) => Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING"><pattern>{pattern}</pattern></item>""");

    /// <summary>A quantity with the unit rows given (each a <c>list</c> element, see <see cref="Row"/>).</summary>
    public static string Quantity(params string[] rows) =>
        $"""<children xsi:type="C_DV_QUANTITY"><rm_type_name>DV_QUANTITY</rm_type_name>{Occurrences(1, 1)}<node_id />{string.Concat(rows)}</children>""";

    /// <summary>A quantity with the unit rows given and the assumed value <paramref name="assumed"/> (its <c>magnitude</c>, <c>units</c> and <c>precision</c> elements).</summary>
    public static string QuantityWithDefault(string assumed, params string[] rows) =>
        $"""<children xsi:type="C_DV_QUANTITY"><rm_type_name>DV_QUANTITY</rm_type_name>{Occurrences(1, 1)}<node_id />{string.Concat(rows)}<assumed_value>{assumed}</assumed_value></children>""";

    /// <summary>A unit row: units, a magnitude range and, when given, a precision range.</summary>
    public static string Row(string units, string magnitude, string precision = "") =>
        $"<list>{magnitude}{precision}<units>{units}</units></list>";

    /// <summary>An ordinal of local codes with the rows given (ordinal, code) and, when given, the assumed row.</summary>
    public static string Ordinal((int Value, string Code)[] rows, (int Value, string Code)? assumed = null) =>
        $"""<children xsi:type="C_DV_ORDINAL"><rm_type_name>DV_ORDINAL</rm_type_name>{Occurrences(1, 1)}<node_id />"""
        + string.Concat(rows.Select(row => $"<list>{OrdinalRow(row)}</list>"))
        + (assumed is { } preset ? $"<assumed_value>{OrdinalRow(preset)}</assumed_value>" : string.Empty)
        + "</children>";

    /// <summary>A local coded text listing <paramref name="codes"/>, whose assumed code is <paramref name="assumed"/>.</summary>
    public static string CodedTextWithDefault(string assumed, params string[] codes) =>
        Complex(
            "DV_CODED_TEXT",
            string.Empty,
            Single(
                "defining_code",
                $"""<children xsi:type="C_CODE_PHRASE"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences(1, 1)}<node_id />"""
                + $"<assumed_value><terminology_id><value>local</value></terminology_id><code_string>{assumed}</code_string></assumed_value>"
                + $"<terminology_id><value>local</value></terminology_id>{string.Concat(codes.Select(code => $"<code_list>{code}</code_list>"))}</children>",
                1,
                1),
            lower: 1);

    /// <summary>A quantity without unit rows: nothing names a unit.</summary>
    public static string UnitlessQuantity() => Complex("DV_QUANTITY", string.Empty, lower: 1);

    private static string Flag(bool value) => value ? "true" : "false";

    private static string OrdinalRow((int Value, string Code) row) =>
        $"<value>{row.Value}</value><symbol><defining_code><terminology_id><value>local</value></terminology_id><code_string>{row.Code}</code_string></defining_code></symbol>";
}
