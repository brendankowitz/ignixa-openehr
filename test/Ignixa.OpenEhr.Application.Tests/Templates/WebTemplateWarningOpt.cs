// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The test template (<see cref="OptText.TestTemplate"/>) with constraints its web template generator warns about but that
/// leave the test bodies' meaning unchanged (original MIT test content): the composition root bound twice in one
/// terminology (<c>duplicate-term-binding</c>), and an optional context element whose code is a value set reference of no
/// recognised form (<c>unrecognised-code-reference</c>). Each adds one warning.
/// </summary>
public static class WebTemplateWarningOpt
{
    /// <summary>The test template named <paramref name="templateId"/>, with each warning's constraint when asked for.</summary>
    public static string Template(string templateId, bool duplicateTermBinding = true, bool unrecognisedCodeReference = true)
    {
        string xml = OptText.TestTemplate(templateId, unrecognisedCodeReference ? CodeReferenceContext : string.Empty);
        string ontology = (unrecognisedCodeReference ? CodeReferenceTerms : string.Empty) + (duplicateTermBinding ? DuplicateBinding : string.Empty);
        return OptText.ReplaceFirst(xml, "</archetype_id>", "</archetype_id>" + ontology);
    }

    // An optional EVENT_CONTEXT other_context tree with one optional coded element, its codes a value set reference.
    private static string CodeReferenceContext =>
        Single("context", 0, 1, Complex("EVENT_CONTEXT", string.Empty, 1, 1,
            Single("other_context", 0, 1, Complex("ITEM_TREE", "at0001", 1, 1,
                $"<attributes xsi:type=\"C_MULTIPLE_ATTRIBUTE\"><rm_attribute_name>items</rm_attribute_name><existence>{OptText.Interval(0, 1)}</existence>"
                + $"<cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique><interval>{OptText.Interval(0, 1)}</interval></cardinality>"
                + Complex("ELEMENT", "at0002", 0, 1, Single("value", 0, 1, Complex("DV_CODED_TEXT", string.Empty, 1, 1, Single("defining_code", 1, 1,
                    $"<children xsi:type=\"C_CODE_REFERENCE\"><rm_type_name>CODE_PHRASE</rm_type_name><occurrences>{OptText.Interval(1, 1)}</occurrences>"
                    + "<node_id /><referenceSetUri>urn:example:colours</referenceSetUri></children>"))))
                + "</attributes>"))));

    private static string CodeReferenceTerms =>
        "<term_definitions code=\"at0001\"><items id=\"text\">Context tree</items></term_definitions>"
        + "<term_definitions code=\"at0002\"><items id=\"text\">Colour</items></term_definitions>";

    private static string DuplicateBinding =>
        "<term_bindings terminology=\"SNOMED-CT\">"
        + "<items code=\"at0000\"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>12345</code_string></value></items>"
        + "<items code=\"at0000\"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>67890</code_string></value></items>"
        + "</term_bindings>";

    private static string Single(string name, int lower, int upper, string children) =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{name}</rm_attribute_name><existence>{OptText.Interval(lower, upper)}</existence>{children}</attributes>";

    private static string Complex(string rmType, string nodeId, int lower, int upper, string attributes) =>
        $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name><occurrences>{OptText.Interval(lower, upper)}</occurrences>"
        + $"<node_id>{nodeId}</node_id>{attributes}</children>";
}
