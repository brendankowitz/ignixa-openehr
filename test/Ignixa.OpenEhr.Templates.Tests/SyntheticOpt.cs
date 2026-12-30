// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Builds small OPT documents for shapes the CNF corpus does not contain. The root's
/// <c>xmlns</c> and the content inside <c>definition</c> are supplied by each test.
/// </summary>
internal static class SyntheticOpt
{
    public const string V1 = "http://schemas.openehr.org/v1";

    public const string V2 = "http://schemas.openehr.org/v2";

    public const string RootArchetypeId = "openEHR-EHR-COMPOSITION.synthetic.v1";

    public static string Occurrences(string lower, string upper) =>
        $"<occurrences><lower_included>true</lower_included><upper_included>true</upper_included>" +
        $"<lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded>" +
        $"<lower>{lower}</lower><upper>{upper}</upper></occurrences>";

    public static string Existence(string lower, string upper) =>
        Occurrences(lower, upper).Replace("occurrences>", "existence>", StringComparison.Ordinal);

    /// <summary>A single attribute holding <paramref name="children"/>.</summary>
    public static string Attribute(string name, string children) =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name>" +
        $"{Existence("0", "1")}{children}</attributes>";

    /// <summary>A <c>C_COMPLEX_OBJECT</c> child holding <paramref name="content"/> (its attributes).</summary>
    public static string ComplexObject(string rmType, string nodeId, string content = "") =>
        $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name>{Occurrences("0", "1")}" +
        $"<node_id>{nodeId}</node_id>{content}</children>";

    /// <summary>A well-formed ELEMENT object, for placing where no C_ATTRIBUTE names its RM attribute.</summary>
    public static string StrayElement(string nodeId) => ComplexObject("ELEMENT", nodeId);

    /// <summary>
    /// Returns the 1-based line and position the XML reader reports for the element whose <c>&lt;</c> is
    /// at <paramref name="index"/>: the position of its name.
    /// </summary>
    public static (int Line, int Position) ElementPosition(string xml, int index)
    {
        var lineStart = xml.LastIndexOf('\n', index, StringComparison.Ordinal) + 1;
        return (xml[..index].Count(c => c == '\n') + 1, index - lineStart + 2);
    }

    /// <summary>A primitive object child whose item is <paramref name="item"/> with the given xsi:type.</summary>
    public static string Primitive(string rmType, string itemType, string item) =>
        $"<children xsi:type=\"C_PRIMITIVE_OBJECT\"><rm_type_name>{rmType}</rm_type_name>{Occurrences("1", "1")}" +
        $"<node_id /><item xsi:type=\"{itemType}\">{item}</item></children>";

    /// <summary>
    /// A template whose definition holds <paramref name="definitionContent"/> after its node id and
    /// before its archetype id, followed by <paramref name="afterDefinition"/> at the root.
    /// </summary>
    public static string Template(
        string definitionContent = "",
        string afterDefinition = "",
        string ns = V1,
        string rootPrefix = "",
        string termDefinitions = "")
    {
        var p = rootPrefix.Length == 0 ? string.Empty : rootPrefix + ":";
        var xmlns = rootPrefix.Length == 0 ? $"xmlns=\"{ns}\"" : $"xmlns:{rootPrefix}=\"{ns}\"";
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <{p}template {xmlns} xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <{p}language><{p}terminology_id><{p}value>ISO_639-1</{p}value></{p}terminology_id><{p}code_string>en</{p}code_string></{p}language>
              <{p}template_id><{p}value>synthetic.en.v1</{p}value></{p}template_id>
              <{p}concept>Synthetic</{p}concept>
              <{p}definition>
                <{p}rm_type_name>COMPOSITION</{p}rm_type_name>
                {Occurrences("1", "1").Replace("<", "<" + p, StringComparison.Ordinal).Replace("<" + p + "/", "</" + p, StringComparison.Ordinal)}
                <{p}node_id>at0000</{p}node_id>
                {definitionContent}
                <{p}archetype_id><{p}value>{RootArchetypeId}</{p}value></{p}archetype_id>
                {termDefinitions}
              </{p}definition>
              {afterDefinition}
            </{p}template>
            """;
    }
}
