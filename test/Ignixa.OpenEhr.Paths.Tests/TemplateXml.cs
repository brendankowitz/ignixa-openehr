// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security;
using System.Text;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths.Tests;

/// <summary>
/// Builds small OPT 1.4 documents for constraint shapes the CNF corpus does not contain (it has no
/// ARCHETYPE_INTERNAL_REF). Every object occurs 1..1 unless stated otherwise.
/// </summary>
internal static class TemplateXml
{
    public const string CompositionId = "openEHR-EHR-COMPOSITION.resolver.v1";

    /// <summary>Parses a template whose COMPOSITION definition holds <paramref name="attributes"/>.</summary>
    public static OperationalTemplate Parse(params string[] attributes)
    {
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>resolver.en.v1</value></template_id>
              <concept>Resolver</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {string.Concat(attributes)}
                <archetype_id><value>{CompositionId}</value></archetype_id>
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return OperationalTemplateParser.Parse(stream);
    }

    public static string Attribute(string name, params string[] children) =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name>" +
        $"{Occurrences(0, 1).Replace("occurrences>", "existence>", StringComparison.Ordinal)}{string.Concat(children)}</attributes>";

    public static string Object(string rmType, string nodeId, params string[] attributes) =>
        $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{SecurityElement.Escape(rmType)}</rm_type_name>{Occurrences(1, 1)}" +
        $"<node_id>{nodeId}</node_id>{string.Concat(attributes)}</children>";

    public static string Root(string rmType, string archetypeId, params string[] attributes) =>
        $"<children xsi:type=\"C_ARCHETYPE_ROOT\"><rm_type_name>{SecurityElement.Escape(rmType)}</rm_type_name>{Occurrences(1, 1)}" +
        $"<node_id>at0000</node_id>{string.Concat(attributes)}<archetype_id><value>{archetypeId}</value></archetype_id></children>";

    /// <summary>An ARCHETYPE_INTERNAL_REF occurring 0..1; an empty <paramref name="nodeId"/> makes it anonymous.</summary>
    public static string Ref(string rmType, string nodeId, string targetPath) =>
        $"<children xsi:type=\"ARCHETYPE_INTERNAL_REF\"><rm_type_name>{SecurityElement.Escape(rmType)}</rm_type_name>{Occurrences(0, 1)}" +
        $"<node_id>{nodeId}</node_id><target_path>{targetPath}</target_path></children>";

    private static string Occurrences(int lower, int upper) =>
        "<occurrences><lower_included>true</lower_included><upper_included>true</upper_included>" +
        "<lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded>" +
        $"<lower>{lower}</lower><upper>{upper}</upper></occurrences>";
}
