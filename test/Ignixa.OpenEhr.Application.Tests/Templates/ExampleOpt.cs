// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// Templates with a required example (original MIT test content): an event composition whose content requires an admin
/// entry with a text and a count element, and variants that constrain what the example cannot meet.
/// </summary>
public static class ExampleOpt
{
    /// <summary>The template with a required example, named <paramref name="templateId"/>; <paramref name="extra"/> is added to the composition.</summary>
    public static string Template(string templateId, string extra = "") =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <template xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns="http://schemas.openehr.org/v1">
          <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
          <template_id><value>{templateId}</value></template_id>
          <concept>Example</concept>
          <definition>
            <rm_type_name>COMPOSITION</rm_type_name>
            {Occurrences(1, 1)}
            <node_id>at0000</node_id>
            {Single("category", Coded("openehr", "433"), 1, 1)}
            {extra}
            <attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>content</rm_attribute_name>{Interval("existence", 0, 1)}
              <cardinality><is_ordered>false</is_ordered><is_unique>false</is_unique>{Interval("interval", 0, null)}</cardinality>
              <children xsi:type="C_ARCHETYPE_ROOT"><rm_type_name>ADMIN_ENTRY</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Single("data", Complex("ITEM_TREE", "at0001", 1, 1,
                    "<attributes xsi:type=\"C_MULTIPLE_ATTRIBUTE\"><rm_attribute_name>items</rm_attribute_name>" + Interval("existence", 0, 1)
                    + $"<cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique>{Interval("interval", 0, null)}</cardinality>"
                    + Complex("ELEMENT", "at0002", 1, 1, Single("value", Complex("DV_TEXT", string.Empty, 1, 1, string.Empty), 0, 1))
                    + Complex("ELEMENT", "at0003", 1, 1, Single("value", Complex("DV_COUNT", string.Empty, 1, 1,
                        Single("magnitude", "<children xsi:type=\"C_PRIMITIVE_OBJECT\"><rm_type_name>INTEGER</rm_type_name>" + Occurrences(1, 1)
                            + "<node_id /><item xsi:type=\"C_INTEGER\">" + Interval("range", 2, 10) + "</item></children>", 1, 1)), 0, 1))
                    + "</attributes>"), 1, 1)}
                <archetype_id><value>openEHR-EHR-ADMIN_ENTRY.example.v1</value></archetype_id>
                <term_definitions code="at0000"><items id="text">Example entry</items></term_definitions>
                <term_definitions code="at0001"><items id="text">Tree</items></term_definitions>
                <term_definitions code="at0002"><items id="text">Note</items></term_definitions>
                <term_definitions code="at0003"><items id="text">Count</items></term_definitions>
              </children>
            </attributes>
            <archetype_id><value>openEHR-EHR-COMPOSITION.example.v1</value></archetype_id>
            <term_definitions code="at0000"><items id="text">Example composition</items></term_definitions>
          </definition>
        </template>
        """;

    /// <summary>A composer constrained to the subject itself, which the example's synthetic composer is not.</summary>
    public static string SelfComposer() => Single("composer", Complex("PARTY_SELF", string.Empty, 1, 1, string.Empty), 1, 1);

    /// <summary>A prohibited composition uid: the example has none, but every committed composition has one.</summary>
    public static string ProhibitedUid() =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name>{Interval("existence", 0, 0)}</attributes>";

    /// <summary>A required composition uid, which no example carries.</summary>
    public static string RequiredUid() =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name>{Interval("existence", 1, 1)}</attributes>";

    private static string Occurrences(int lower, int? upper) => Interval("occurrences", lower, upper);

    private static string Interval(string element, int lower, int? upper) =>
        $"<{element}><lower_included>true</lower_included><upper_included>{(upper is null ? "false" : "true")}</upper_included>"
        + $"<lower_unbounded>false</lower_unbounded><upper_unbounded>{(upper is null ? "true" : "false")}</upper_unbounded>"
        + $"<lower>{lower}</lower>{(upper is null ? string.Empty : $"<upper>{upper}</upper>")}</{element}>";

    private static string Single(string name, string children, int lower, int upper) =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name>{Interval("existence", lower, upper)}{children}</attributes>";

    private static string Complex(string rmType, string nodeId, int lower, int? upper, string attributes) =>
        $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name>{Occurrences(lower, upper)}<node_id>{nodeId}</node_id>{attributes}</children>";

    private static string Coded(string terminology, string code) =>
        Complex("DV_CODED_TEXT", string.Empty, 1, 1, Single(
            "defining_code",
            $"<children xsi:type=\"C_CODE_PHRASE\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences(1, 1)}<node_id /><terminology_id><value>{terminology}</value></terminology_id><code_list>{code}</code_list></children>",
            1,
            1));
}
