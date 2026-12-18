// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Builds small operational templates in memory (original MIT test content), for shapes a single test needs: a
/// <c>COMPOSITION</c> root whose <c>content</c> holds the cluster <see cref="ClusterId"/>.
/// </summary>
internal static class OptXml
{
    public const string ClusterId = "openEHR-EHR-CLUSTER.sdt_inline.v1";

    /// <summary>The path of the content cluster.</summary>
    public const string Cluster = "/content[" + ClusterId + "]";

    /// <summary>Returns a template whose composition holds <paramref name="compositionAttributes"/>, then the content cluster.</summary>
    /// <param name="clusterItems">The objects of the cluster's <c>items</c>.</param>
    /// <param name="terms">The cluster's term definitions (see <see cref="Term"/>).</param>
    /// <param name="compositionAttributes">Further attributes of the composition, written before <c>content</c>.</param>
    /// <param name="constraints">The template-level default value constraints.</param>
    public static string Template(string clusterItems, string terms = "", string compositionAttributes = "", string constraints = "") =>
        Composition(Root("CLUSTER", ClusterId, Multiple("items", clusterItems), terms), compositionAttributes, constraints);

    /// <summary>Returns a template whose composition holds <paramref name="compositionAttributes"/>, then <paramref name="content"/>.</summary>
    /// <param name="content">The objects of the composition's <c>content</c> (see <see cref="Root"/>).</param>
    /// <param name="compositionAttributes">Further attributes of the composition, written before <c>content</c>.</param>
    /// <param name="constraints">The template-level default value constraints.</param>
    /// <param name="ontologies">Component ontologies (see <see cref="Ontology"/>), written after the definition.</param>
    public static string Composition(string content, string compositionAttributes = "", string constraints = "", string ontologies = "") =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <template xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns="http://schemas.openehr.org/v1">
          <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
          <template_id><value>sdt_inline.v1</value></template_id>
          <concept>SDT inline</concept>
          <definition>
            <rm_type_name>COMPOSITION</rm_type_name>
            {Occurrences(1, 1)}
            <node_id>at0000</node_id>
            {compositionAttributes}
            {Multiple("content", content)}
            <archetype_id><value>openEHR-EHR-COMPOSITION.sdt_inline.v1</value></archetype_id>
            <term_definitions code="at0000"><items id="text">Inline</items></term_definitions>
          </definition>
          {ontologies}
          {(constraints.Length == 0 ? string.Empty : $"<constraints>{constraints}</constraints>")}
        </template>
        """;

    public static string Occurrences(int lower, int? upper, bool lowerIncluded = true, bool upperIncluded = true) =>
        Interval("occurrences", lower, upper, lowerIncluded, upperIncluded);

    /// <summary>An integer interval; a bound is excluded when its flag is <see langword="false"/>.</summary>
    public static string Interval(string element, int lower, int? upper, bool lowerIncluded = true, bool upperIncluded = true) =>
        $"<{element}><lower_included>{Bool(lowerIncluded)}</lower_included><upper_included>{Bool(upper is not null && upperIncluded)}</upper_included>"
        + $"<lower_unbounded>false</lower_unbounded><upper_unbounded>{Bool(upper is null)}</upper_unbounded>"
        + $"<lower>{lower}</lower>{(upper is null ? string.Empty : $"<upper>{upper}</upper>")}</{element}>";

    /// <summary>A single-valued attribute with existence <paramref name="lower"/>..<paramref name="upper"/>.</summary>
    public static string Single(string name, string children, int lower = 0, int upper = 1, bool lowerIncluded = true, bool upperIncluded = true) =>
        $"""<attributes xsi:type="C_SINGLE_ATTRIBUTE"><rm_attribute_name>{name}</rm_attribute_name>{Interval("existence", lower, upper, lowerIncluded, upperIncluded)}{children}</attributes>""";

    /// <summary>A container attribute with existence 0..1 and the cardinality <paramref name="lower"/>..<paramref name="upper"/>.</summary>
    public static string Multiple(string name, string children, int lower = 0, int? upper = null, bool lowerIncluded = true, bool upperIncluded = true) =>
        $"""<attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>{name}</rm_attribute_name>{Interval("existence", 0, 1)}"""
        + $"<cardinality><is_ordered>false</is_ordered><is_unique>false</is_unique>{Interval("interval", lower, upper, lowerIncluded, upperIncluded)}</cardinality>{children}</attributes>";

    /// <summary>A complex object occurring <paramref name="lower"/>..<paramref name="upper"/> times.</summary>
    public static string Complex(string rmType, string nodeId, string attributes = "", int lower = 0, int? upper = 1, bool lowerIncluded = true, bool upperIncluded = true) =>
        $"""<children xsi:type="C_COMPLEX_OBJECT"><rm_type_name>{rmType}</rm_type_name>{Occurrences(lower, upper, lowerIncluded, upperIncluded)}<node_id>{nodeId}</node_id>{attributes}</children>""";

    /// <summary>An archetype root occurring 0..1 times.</summary>
    public static string Root(string rmType, string archetypeId, string attributes, string terms = "") =>
        $"""<children xsi:type="C_ARCHETYPE_ROOT"><rm_type_name>{rmType}</rm_type_name>{Occurrences(0, 1)}<node_id>at0000</node_id>{attributes}"""
        + $"<archetype_id><value>{archetypeId}</value></archetype_id>{terms}</children>";

    /// <summary>An internal reference to <paramref name="targetPath"/>.</summary>
    public static string Reference(string rmType, string nodeId, string targetPath, int lower = 0, int? upper = 1) =>
        $"""<children xsi:type="ARCHETYPE_INTERNAL_REF"><rm_type_name>{rmType}</rm_type_name>{Occurrences(lower, upper)}<node_id>{nodeId}</node_id><target_path>{targetPath}</target_path></children>""";

    /// <summary>An archetype slot occurring 0..1 times.</summary>
    public static string Slot(string rmType, string nodeId) =>
        $"""<children xsi:type="ARCHETYPE_SLOT"><rm_type_name>{rmType}</rm_type_name>{Occurrences(0, 1)}<node_id>{nodeId}</node_id></children>""";

    /// <summary>
    /// An archetype slot occurring 0..1 times whose assertions are <c>archetype_id/value matches {/pattern/}</c>, one per
    /// pattern: <paramref name="includes"/>, then <paramref name="excludes"/>.
    /// </summary>
    public static string Slot(string rmType, string nodeId, string[] includes, string[] excludes) =>
        $"""<children xsi:type="ARCHETYPE_SLOT"><rm_type_name>{rmType}</rm_type_name>{Occurrences(0, 1)}<node_id>{nodeId}</node_id>"""
        + string.Concat(includes.Select(pattern => Assertion("includes", pattern)))
        + string.Concat(excludes.Select(pattern => Assertion("excludes", pattern)))
        + "</children>";

    private static string Assertion(string element, string pattern) =>
        $"""<{element}><expression xsi:type="EXPR_BINARY_OPERATOR"><type>Boolean</type><operator>2007</operator><precedence_overridden>false</precedence_overridden>"""
        + """<left_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="xs:string" xmlns:xs="http://www.w3.org/2001/XMLSchema">archetype_id/value</item><reference_type>attribute</reference_type></left_operand>"""
        + $"""<right_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="C_STRING"><pattern>{Escaped(pattern)}</pattern></item><reference_type>constraint</reference_type></right_operand>"""
        + $"</expression></{element}>";

    /// <summary>An element whose value is the single <paramref name="valueRmType"/> object.</summary>
    public static string Element(string nodeId, string valueRmType = "DV_TEXT", string attributes = "", int lower = 0, int? upper = 1) =>
        Complex("ELEMENT", nodeId, attributes + Single("value", Complex(valueRmType, string.Empty, lower: 1)), lower, upper);

    /// <summary>A <c>DV_TEXT</c> name constrained to the listed strings, open when <paramref name="open"/>.</summary>
    public static string NameList(bool open, params string[] names) =>
        Single(
            "name",
            Complex("DV_TEXT", string.Empty, Single("value", $"""<children xsi:type="C_PRIMITIVE_OBJECT"><rm_type_name>STRING</rm_type_name>{Occurrences(1, 1)}<node_id />"""
                + $"""<item xsi:type="C_STRING">{string.Concat(names.Select(name => $"<list>{Escaped(name)}</list>"))}{(open ? "<list_open>true</list_open>" : string.Empty)}</item></children>""", 1, 1), lower: 1),
            1,
            1);

    /// <summary>A <c>CODE_PHRASE</c> constraint on <paramref name="terminology"/> listing <paramref name="codes"/>.</summary>
    public static string CodePhrase(string terminology, params string[] codes) =>
        $"""<children xsi:type="C_CODE_PHRASE"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences(1, 1)}<node_id />"""
        + $"<terminology_id><value>{terminology}</value></terminology_id>{string.Concat(codes.Select(code => $"<code_list>{code}</code_list>"))}</children>";

    /// <summary>A <c>DV_CODED_TEXT</c> object whose <c>defining_code</c> lists <paramref name="codes"/> of <paramref name="terminology"/>.</summary>
    public static string CodedText(string terminology, params string[] codes) =>
        Complex("DV_CODED_TEXT", string.Empty, Single("defining_code", CodePhrase(terminology, codes), 1, 1), lower: 1);

    /// <summary>A component ontology of <paramref name="archetypeId"/> with <paramref name="terms"/> (code, text) in <paramref name="language"/>.</summary>
    public static string Ontology(string archetypeId, string language, IEnumerable<(string Code, string Text)> terms) =>
        $"""<component_ontologies archetype_id="{archetypeId}"><term_definitions language="{language}">"""
        + string.Concat(terms.Select(term => $"""<items code="{term.Code}"><items id="text">{Escaped(term.Text)}</items></items>"""))
        + "</term_definitions></component_ontologies>";

    public static string Term(string code, string text) => $"""<term_definitions code="{code}"><items id="text">{Escaped(text)}</items></term_definitions>""";

    /// <summary>Term bindings in <paramref name="terminology"/>: each local code bound to a code string of that terminology (see <see cref="Root"/>'s terms).</summary>
    public static string TermBindings(string terminology, params (string Code, string Target)[] bindings) =>
        $"""<term_bindings terminology="{Escaped(terminology)}">"""
        + string.Concat(bindings.Select(binding => $"""<items code="{Escaped(binding.Code)}"><value><terminology_id><value>{Escaped(terminology)}</value></terminology_id>"""
            + $"<code_string>{Escaped(binding.Target)}</code_string></value></items>"))
        + "</term_bindings>";

    private static string Bool(bool value) => value ? "true" : "false";

    private static string Escaped(string text) => System.Security.SecurityElement.Escape(text);
}
