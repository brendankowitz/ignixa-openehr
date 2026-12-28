// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The inputs of the parser baseline, by category: <c>corpus/</c> (every vendored OPT, named by its path under
/// <c>vendor/</c>), <c>testdata/</c> (the repository-authored OPTs), <c>default-xml/</c> (forms of XML inside a retained
/// template default value), <c>xml-form/</c> (forms of XML elsewhere in a template), <c>limits/</c> (inputs at or around
/// a parser limit) and <c>refused/</c> (malformed XML and templates the parser refuses). Synthetic documents have their
/// line endings normalized to LF, so they are the same on every platform; raw CR is written only where a case says so.
/// </summary>
internal static class ParserBaselineCases
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private const int IdentifierCap = 256;

    private const int NestingBound = 64;

    private const int XmlDepthBound = 512;

    private const long DefaultMax = OperationalTemplateParser.DefaultMaxCharactersInDocument;

    // Output folders the csproj copies vendored OPTs to, with the folder each mirrors under vendor/.
    private static readonly (string Output, string Vendor)[] CorpusRoots =
    [
        ("cnf", "openehr-cnf-templates"),
        ("kds-laborbericht", "openfhir-fixtures/kds/laborbericht"),
        ("vendor-opt", string.Empty),
    ];

    private static readonly Lazy<Dictionary<string, ParserBaselineCase>> ByName =
        new(() => All().ToDictionary(c => c.Name, StringComparer.Ordinal));

    public static IEnumerable<string> Names => ByName.Value.Keys.Order(StringComparer.Ordinal);

    public static TheoryData<string> NameData => new(Names);

    public static ParserBaselineCase Get(string name) => ByName.Value[name];

    private static IEnumerable<ParserBaselineCase> All() =>
        [.. Corpus(), .. DefaultXml(), .. XmlForm(), .. Limits(), .. Refused()];

    private static IEnumerable<ParserBaselineCase> Corpus()
    {
        foreach (var (output, vendor) in CorpusRoots)
        {
            var root = Path.Combine(AppContext.BaseDirectory, output);
            foreach (var file in Directory.EnumerateFiles(root, "*.opt", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
                yield return new($"corpus/{(vendor.Length == 0 ? relative : $"{vendor}/{relative}")}", () => File.OpenRead(file));
            }
        }

        var testData = Path.Combine(AppContext.BaseDirectory, "TestData");
        foreach (var file in Directory.EnumerateFiles(testData, "*.opt", SearchOption.TopDirectoryOnly))
        {
            yield return new($"testdata/{Path.GetFileName(file)}", () => File.OpenRead(file));
        }
    }

    private static IEnumerable<ParserBaselineCase> DefaultXml()
    {
        yield return Case("default-xml/plain", Defaults(Default("<value>x</value>")));
        yield return Case("default-xml/cdata", Defaults(Default("<value><![CDATA[a < b & c ]]> ]]&gt; after</value>")));
        yield return Case("default-xml/cdata-adjacent-text", Defaults(Default("<value>pre<![CDATA[mid]]>post<![CDATA[]]>end</value>")));
        yield return Case("default-xml/cdata-whitespace-only", Defaults(Default("<value><![CDATA[   ]]></value><![CDATA[\n]]>")));
        yield return Case("default-xml/comments", Defaults(Default("<!-- lead --><value>x<!--inner-->y</value><!---->")));
        yield return Case("default-xml/processing-instructions", Defaults(Default("<?lead data?><value>x<?pi?>y<?pi2   spaced   data ?></value>")));
        yield return Case("default-xml/mixed-content", Defaults(Default("text <value>x</value> tail <b/>more")));
        yield return Case("default-xml/whitespace-only-text", Defaults(Default("\n  <value>x</value>\n\t<other>   </other>  ")));
        yield return Case("default-xml/xml-space-preserve", Defaults(Default(
            "  <value>  x  </value>\n  <inner xml:space=\"default\">  </inner>  ", " xml:space=\"preserve\"")));
        yield return Case("default-xml/xml-lang", Defaults(Default("<value xml:lang=\"en\">x</value>", " xml:lang=\"de-CH\"")));
        yield return Case("default-xml/prefixed-names", Defaults(Default(
            "<d:value d:attr=\"1\" plain=\"2\">x</d:value><d:empty/>", " xmlns:d=\"urn:d\"")));
        yield return Case("default-xml/prefix-redeclared", Defaults(Default(
            "<d:a xmlns:d=\"urn:d2\"><d:b d:c=\"1\"/></d:a><d:a/>", " xmlns:d=\"urn:d1\"")));
        yield return Case("default-xml/default-namespace-undeclared", Defaults(Default("<value xmlns=\"\">x<inner/></value><value>y</value>")));
        yield return Case("default-xml/default-namespace-redeclared-inside", Defaults(Default(
            "<value xmlns=\"urn:other\">x<inner xmlns=\"\"/><inner2/></value>")));
        yield return Case("default-xml/default-namespace-declared-on-value", Defaults(Default("<value>x</value>", $" xmlns=\"{V1}\"")));
        yield return Case("default-xml/default-namespace-declared-on-children", Defaults(
            $"<children xmlns=\"{V1}\"><default_value xsi:type=\"DV_TEXT\"><value>x</value></default_value></children>"));
        yield return Case("default-xml/default-namespace-other-on-value", Defaults(Default("<value>x</value>", " xmlns=\"urn:other\"")));
        yield return Case("default-xml/default-namespace-also-bound-to-prefix-on-value", Defaults(Default(
            "<value>x</value><v1:value>y</v1:value>", $" xmlns:v1=\"{V1}\"")));
        yield return Case("default-xml/xsi-type-prefix-bound-to-default-namespace", Defaults(
            Default("<value>x</value>", type: "oe:DV_TEXT"), $" xmlns:oe=\"{V1}\""));
        yield return Case("default-xml/xsi-type-prefix-bound-to-v2", Defaults(
            Default("<value>x</value>", type: "oe:DV_TEXT"), $" xmlns:oe=\"{V2}\""));
        yield return Case("default-xml/xsi-type-prefix-declared-on-root", Defaults(Default("<value>x</value>", type: "oe:DV_TEXT"))
            .Replace("xmlns:xsi=", $"xmlns:oe=\"{V2}\" xmlns:xsi=", StringComparison.Ordinal));
        yield return Case("default-xml/prefix-bound-twice-to-one-namespace", Defaults(Default(
            "<q:x p:y=\"1\" q:z=\"2\"/><p:x/>", " xmlns:p=\"urn:same\" xmlns:q=\"urn:same\"")));
        yield return Case("default-xml/attribute-prefix-declared-on-ancestor", Defaults(
            Default("<value anc:attr=\"1\">x</value>"), " xmlns:anc=\"urn:anc\""));
        yield return Case("default-xml/element-prefix-declared-on-ancestor", Defaults(
            Default("<anc:value>x</anc:value>"), " xmlns:anc=\"urn:anc\""));
        yield return Case("default-xml/inherited-declarations-order", Template(afterDefinition:
            "<constraints xmlns:a=\"urn:a\" xmlns:b=\"urn:b\">" +
            "<attributes xmlns:c=\"urn:c\"><rm_attribute_name>value</rm_attribute_name>" +
            "<children xmlns:a=\"urn:a2\" xmlns:e=\"urn:e\">" +
            "<default_value xsi:type=\"DV_TEXT\" xmlns:b=\"urn:b2\"><value>x</value></default_value></children>" +
            "<differential_path>/a</differential_path></attributes></constraints>"));
        yield return Case("default-xml/xsi-alias-prefix", Defaults(
            $"<children><default_value xmlns:i=\"{Xsi}\" i:type=\"DV_TEXT\"><value>x</value></default_value></children>"));
        yield return Case("default-xml/xsi-malformed-namespace", Defaults(
            "<children><default_value xmlns:m=\"http //www.w3.org/2001/XMLSchema-instance\" m:type=\"DV_TEXT\"><value>x</value></default_value></children>"));
        yield return Case("default-xml/character-references", Defaults(Default(
            "<value a=\"&#9;&#10;&#13;x&#x20;\">&#13;&#10;&#9;&#x1F331;&#65;&#xD;&#xA;</value>")));
        yield return RawLineBreaks("default-xml/raw-line-breaks", Defaults(Default(
            "<value a=\"1@CR@2@LF@3@CRLF@4\">a@CR@b@LF@c@CRLF@d@CR@</value>@CRLF@<after/>")));
        yield return Case("default-xml/empty-element-forms", Defaults(Default(
            "<a/><b></b><c> </c><d><!----></d><e attr=\"\"/><f><![CDATA[]]></f><g />")));
        yield return Case("default-xml/attribute-quotes", Defaults(Default("<value a='say \"hi\"' b=\"it's\" c='&apos;&quot;'>x</value>")));
        yield return Case("default-xml/entity-escapes", Defaults(Default(
            "<value a=\"&lt;&gt;&amp;&quot;&apos;\">&lt;&gt;&amp;&quot;&apos;]]&gt;</value>")));
        yield return Case("default-xml/non-ascii-raw", Defaults(Default("<value a=\"\u00e9\">\U0001F331 \u00fc \u00df \u4e2d</value>")));
        yield return Case("default-xml/nested-xsi-type-undeclared-prefix", Defaults(Default("<value xsi:type=\"zz:FOO\">x</value>")));
        yield return Case("default-xml/coded-value", Defaults(Default(
            "<value>x</value><defining_code><terminology_id><value>local</value></terminology_id><code_string>at0001</code_string></defining_code>",
            type: "DV_CODED_TEXT")));
        yield return Case("default-xml/override-with-attributes", Defaults(
            "<children>" + Header("DV_CODED_TEXT", "at0004") +
            Attribute("defining_code", ComplexObject("CODE_PHRASE", string.Empty, Attribute("terminology_id", ComplexObject("TERMINOLOGY_ID", string.Empty)))) +
            Attribute("mappings", ComplexObject("TERM_MAPPING", string.Empty)) +
            "<default_value xsi:type=\"DV_TEXT\"><value>none</value></default_value></children>"));
        yield return Case("default-xml/header-only-override", Defaults($"<children>{Header("DV_TEXT", string.Empty)}</children>"));
        yield return Case("default-xml/typed-override", Defaults(
            $"<children xsi:type=\"oe:T_COMPLEX_OBJECT\" xmlns:oe=\"{V1}\">{Header("DV_TEXT", "at0003")}" +
            "<default_value xsi:type=\"DV_TEXT\"><value>none</value></default_value></children>"));
        yield return Case("default-xml/several-attributes-and-children", Template(afterDefinition:
            $"<constraints xmlns:oe=\"{V1}\">" +
            ConstraintAttribute("value", "/a", Default("<value>first</value>", type: "oe:DV_TEXT") + Default("<magnitude>2</magnitude>", type: "DV_COUNT")) +
            ConstraintAttribute("null_flavour", "/b", Default("<value>true</value>", type: "DV_BOOLEAN")) +
            "</constraints>"));
    }

    private static IEnumerable<ParserBaselineCase> XmlForm()
    {
        yield return Case("xml-form/minimal", Template());
        yield return Case("xml-form/no-xml-declaration", Template()[(Template().IndexOf('\n', StringComparison.Ordinal) + 1)..]);
        yield return Bytes("xml-form/utf8-bom", [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Normalize(Template()))]);
        yield return Bytes("xml-form/utf16-document", [
            .. Encoding.Unicode.GetPreamble(),
            .. Encoding.Unicode.GetBytes(Normalize(Template()).Replace("utf-8", "utf-16", StringComparison.Ordinal)),
        ]);
        yield return Case("xml-form/concept-mixed-nodes", WithConcept("<concept>Syn<!--c-->the<?p d?>tic<![CDATA[ & more]]>&amp;</concept>"));
        yield return Case("xml-form/concept-empty-element", WithConcept("<concept/>"));
        yield return Case("xml-form/concept-empty-cdata", WithConcept("<concept><![CDATA[]]></concept>"));
        yield return Case("xml-form/concept-whitespace", WithConcept("<concept>\n  Synthetic  \t</concept>"));
        yield return Case("xml-form/node-id-references-and-comments", Template()
            .Replace("<node_id>at0000</node_id>", "<node_id> at&#48;000<!--x--> </node_id>", StringComparison.Ordinal));
        yield return Case("xml-form/comments-and-pis-everywhere", Normalize(Template(definitionContent: "<!--in definition--><?pi data?>", afterDefinition: "<!--after definition-->"))
            .Replace("?>\n<template", "?>\n<!--before root--><?before x?>\n<template", StringComparison.Ordinal) + "\n<!--after root--><?after?>\n");
        yield return Case("xml-form/whitespace-cdata-in-structure", Template(definitionContent: "<![CDATA[  ]]>"));
        yield return Case("xml-form/whitespace-character-references-in-structure", Template(definitionContent: "&#32;&#10;&#9;"));
        yield return Case("xml-form/xml-space-preserve-in-structure", Template()
            .Replace("<definition>", "<definition xml:space=\"preserve\">", StringComparison.Ordinal));
        yield return Case("xml-form/prefixed-root", Template(rootPrefix: "oe"));
        yield return Case("xml-form/v2-namespace", Template(ns: V2));
        yield return Case("xml-form/child-prefixed-same-namespace", WithConcept($"<x:concept xmlns:x=\"{V1}\">Synthetic</x:concept>"));
        yield return Case("xml-form/xsi-alias-on-object", Template(definitionContent: Attribute("content",
            $"<children xmlns:i=\"{Xsi}\" i:type=\"C_COMPLEX_OBJECT\"><rm_type_name>SECTION</rm_type_name>{Occurrences("0", "1")}<node_id>at0001</node_id></children>")));
        yield return Case("xml-form/xsi-type-openehr-prefix", Template(definitionContent: Attribute("content",
            $"<children xsi:type=\"oe:C_COMPLEX_OBJECT\" xmlns:oe=\"{V1}\"><rm_type_name>SECTION</rm_type_name>{Occurrences("0", "1")}<node_id>at0001</node_id></children>")));
        yield return Case("xml-form/whitespace-padded-identifiers", Template(definitionContent: Attribute("content", ComplexObject(" SECTION\n", "  at0001\n "))));
        yield return Case("xml-form/stray-element-warnings", Template(definitionContent: StrayElement("at0001") + "\n" + StrayElement("at0002")));
        yield return Case("xml-form/term-definitions-in-definition", Template(termDefinitions:
            "<term_definitions code=\"at0000\"><items id=\"text\">Synthetic</items><items id=\"description\">D &amp; <![CDATA[E]]></items></term_definitions>"));
        yield return Case("xml-form/ontologies", Template(afterDefinition:
            $"<ontology archetype_id=\"{RootArchetypeId}\"><term_definitions language=\"en\"><items code=\"at0000\">" +
            "<items id=\"text\">T &amp; <![CDATA[U]]></items><items id=\"description\">D</items></items></term_definitions></ontology>" +
            $"<component_ontologies archetype_id=\"{RootArchetypeId}\"><term_definitions language=\"de\"><items code=\"at0000\">" +
            "<items id=\"text\">T</items></items></term_definitions></component_ontologies>"));
        yield return Case("xml-form/attribute-value-normalization", Template(afterDefinition:
            $"<ontology archetype_id=\"{RootArchetypeId}\"><term_definitions language=\"e\nn\"><items code=\"&#32;at0000\t\">" +
            "<items id=\"te&#10;xt\">T</items></items></term_definitions></ontology>"));
        yield return Case("xml-form/slot-expression-leaf", Template(definitionContent: Slot(
            "<expression xsi:type=\"EXPR_LEAF\"><type>String</type>" +
            "<item xsi:type=\"xs string\" xmlns:xs=\"http //www.w3.org/2001/XMLSchema\">archetype_id/value</item>" +
            "<reference_type>attribute</reference_type></expression>")));
    }

    private static IEnumerable<ParserBaselineCase> Limits()
    {
        yield return Case("limits/xml-depth-at-bound", Template(afterDefinition: SkippedSubtree(XmlDepthBound)));
        yield return Case("limits/nesting-at-bound", Template(definitionContent: NestedObjects(NestingBound - 1)));
        yield return Case("limits/expression-nesting-at-bound", Template(definitionContent: Slot(NestedExpression("expression", NestingBound - 1))));
        yield return Case("limits/default-depth-at-bound", Defaults($"<children>{NestedDefault(NestingBound - 1)}</children>"));
        yield return Case("limits/identifier-at-cap", Template(definitionContent: Attribute("content", ComplexObject("SECTION", "at" + new string('1', IdentifierCap - 2)))));
        yield return Case("limits/default-code-string-at-cap", Defaults(Default(CodedDefault(new string('c', IdentifierCap)), type: "DV_CODED_TEXT")));
        yield return Case("limits/declarations-at-limit", ScopedDefault(Declarations("n", 63), Declarations("m", 63) + Declarations("n", 20)));

        var document = Normalize(Template());
        yield return Case("limits/max-characters-equal-to-length", document, document.Length);
        yield return Case("limits/max-characters-one-under-length", document, document.Length - 1);

        var withinDocument = RetainedAgainstDocument(defaults: 1);
        yield return Case("limits/retained-default-xml-within-document-length", withinDocument, withinDocument.Length + 64);
        var overDocument = RetainedAgainstDocument(defaults: 4);
        yield return Case("limits/retained-default-xml-over-document-length", overDocument, overDocument.Length + 64);
    }

    private static IEnumerable<ParserBaselineCase> Refused()
    {
        var template = Normalize(Template());
        var declaration = template[..(template.IndexOf('\n', StringComparison.Ordinal) + 1)];
        yield return Case("refused/empty-document", string.Empty);
        yield return Case("refused/declaration-only", declaration);
        yield return Case("refused/not-well-formed-unclosed", template[..template.LastIndexOf("</template>", StringComparison.Ordinal)]);
        yield return Case("refused/not-well-formed-mismatched-tag", template.Replace("</concept>", "</concepts>", StringComparison.Ordinal));
        yield return Case("refused/text-before-root", "junk" + template[declaration.Length..]);
        yield return Case("refused/illegal-character-reference", WithConcept("<concept>&#0;</concept>"));
        yield return Case("refused/undefined-entity", WithConcept("<concept>&foo;</concept>"));
        yield return Case("refused/duplicate-attribute", WithConcept("<concept a=\"1\" a=\"2\">Synthetic</concept>"));
        yield return Case("refused/duplicate-expanded-attribute", WithConcept(
            "<concept xmlns:p=\"urn:x\" xmlns:q=\"urn:x\" p:a=\"1\" q:a=\"2\">Synthetic</concept>"));
        yield return Case("refused/empty-prefix-undeclaration", WithConcept("<concept xmlns:p=\"\">Synthetic</concept>"));
        yield return Case("refused/undeclared-element-prefix", WithConcept("<x:concept>Synthetic</x:concept>"));
        var longPrefix = new string('p', 300);
        yield return Case("refused/undeclared-element-prefix-long", WithConcept($"<{longPrefix}:concept>Synthetic</{longPrefix}:concept>"));
        yield return Case("refused/dtd", declaration + "<!DOCTYPE template [<!ENTITY e \"x\">]>\n" + template[declaration.Length..]);
        yield return Case("refused/xml-depth-over-bound", Template(afterDefinition: SkippedSubtree(XmlDepthBound + 1)));
        yield return Case("refused/nesting-over-bound", Template(definitionContent: NestedObjects(NestingBound)));
        yield return Case("refused/expression-nesting-over-bound", Template(definitionContent: Slot(NestedExpression("expression", NestingBound))));
        yield return Case("refused/default-depth-over-bound", Defaults($"<children>{NestedDefault(NestingBound)}</children>"));
        yield return Budget("refused/diagnostic-budget-warning", Template(definitionContent: StrayElement("at0001")), DiagnosticBudget.Reserve + 1);
        yield return Budget("refused/diagnostic-budget-error", Template(afterDefinition: "<a/>"), DiagnosticBudget.Reserve + 10);
        yield return Case("refused/diagnostic-budget-long-warnings", Template(definitionContent:
            string.Concat(Enumerable.Range(0, 1000).Select(i => StrayElement($"at{i:D4}" + new string('x', IdentifierCap - 6))))));
        yield return Case("refused/parser-warning-limit", Template(definitionContent: string.Concat(Enumerable.Repeat(StrayElement("at0001"), 1025))));
        var twoMegabytes = Default($"<value>{new string('a', 2 * 1024 * 1024)}</value>");
        yield return Case("refused/retained-default-xml-over-limit", Template(afterDefinition:
            $"<constraints>{ConstraintAttribute("value", "/a", twoMegabytes)}{ConstraintAttribute("value", "/b", twoMegabytes)}</constraints>"));
        yield return Case("refused/declarations-over-limit", ScopedDefault(Declarations("n", 63), Declarations("m", 64)));
        yield return Case("refused/declarations-over-limit-on-one-element", ScopedDefault(Declarations("n", 129), Declarations("n", 129)));
        yield return Case("refused/undeclared-xsi-type-prefix-on-default", Template(afterDefinition:
            $"<constraints>{ConstraintAttribute("value", "/a", $"<children xmlns:oe=\"{V1}\"><default_value xsi:type=\"oe:DV_TEXT\"><value>x</value></default_value></children>")}" +
            $"{ConstraintAttribute("value", "/a", "<children><default_value xsi:type=\"oe:DV_TEXT\"><value>x</value></default_value></children>")}</constraints>"));
        yield return Case("refused/undeclared-xsi-type-prefix-on-object", Template(definitionContent: Attribute("content", "<children xsi:type=\"zz:C_COMPLEX_OBJECT\" />")));
        yield return Case("refused/malformed-xsi-type", Template(definitionContent: Attribute("content", "\n<children xsi:type=\"a:b:c\" />")));
        yield return Case("refused/missing-xsi-type", Template(definitionContent: Attribute("content", "<children />")));
        yield return Case("refused/wrong-root-name", $"<templates xmlns=\"{V1}\" />");
        yield return Case("refused/wrong-root-namespace", "<template xmlns=\"urn:other\" />");
        yield return Case("refused/root-without-namespace", "<template />");
        yield return Case("refused/unexpected-element", Template(afterDefinition: "<a/>"));
        yield return Case("refused/unexpected-element-long-name", Template(afterDefinition: $"<{new string('a', 1000)}/>"));
        yield return Case("refused/unexpected-text", Template(definitionContent: "junk"));
        yield return Case("refused/unexpected-text-after-line-break", Template(definitionContent: "\n   junk\n"));
        yield return Case("refused/unexpected-text-cdata", Template(definitionContent: "<![CDATA[junk]]>"));
        yield return Case("refused/unexpected-text-after-comment", Template(definitionContent: "  <!--c-->junk"));
        yield return Case("refused/child-in-other-namespace", WithConcept("<concept xmlns=\"urn:other\">Synthetic</concept>"));
        yield return Case("refused/identifier-over-cap", Template(definitionContent: Attribute("content", ComplexObject("SECTION", "at" + new string('1', IdentifierCap - 1)))));
        yield return Case("refused/identifier-over-cap-across-text-nodes", Template(definitionContent: Attribute("content",
            ComplexObject("SECTION", "at" + new string('1', 198) + "<!--c-->" + new string('2', 50) + "<![CDATA[" + new string('3', 7) + "]]>"))));
        yield return Case("refused/attribute-identifier-over-cap", Template(termDefinitions:
            $"<term_definitions code=\"{new string('a', IdentifierCap + 1)}\"><items id=\"text\">Synthetic</items></term_definitions>"));
        yield return Case("refused/prefixed-identifier-attribute", Template(termDefinitions:
            "<term_definitions x:code=\"at0000\" xmlns:x=\"urn:x\"><items id=\"text\">Synthetic</items></term_definitions>"));
        yield return Case("refused/default-code-string-over-cap", Defaults(Default(CodedDefault(new string('c', IdentifierCap + 1)), type: "DV_CODED_TEXT")));
        yield return Case("refused/default-prefixed-code-string-over-cap", Defaults(Default(
            $"<value>x</value><defining_code><x:code_string xmlns:x=\"urn:x\">{new string('c', IdentifierCap + 1)}</x:code_string></defining_code>",
            type: "DV_CODED_TEXT")));
        yield return Case("refused/default-xsi-type-over-cap", Defaults(Default("<value>x</value>", type: new string('T', IdentifierCap + 1))));
        yield return Case("refused/max-characters-exceeded", template, 100);
        yield return Case("refused/invalid-integer", Template(definitionContent: Attribute("content", ComplexObject("SECTION", "at0001")
            .Replace("<lower>0</lower>", "<lower>x</lower>", StringComparison.Ordinal))));
        yield return Case("refused/missing-required-element", template.Replace("<concept>Synthetic</concept>", string.Empty, StringComparison.Ordinal));
        yield return Case("refused/duplicate-element", template.Replace("<concept>Synthetic</concept>", "<concept>A</concept><concept>B</concept>", StringComparison.Ordinal));
    }

    private static ParserBaselineCase Case(string name, string xml, long maxCharactersInDocument = DefaultMax) =>
        new(name, () => new MemoryStream(Encoding.UTF8.GetBytes(Normalize(xml))), maxCharactersInDocument);

    private static ParserBaselineCase Budget(string name, string xml, int diagnosticLimit) =>
        new(name, () => new MemoryStream(Encoding.UTF8.GetBytes(Normalize(xml))), DefaultMax, diagnosticLimit);

    private static ParserBaselineCase Bytes(string name, byte[] document) => new(name, () => new MemoryStream(document));

    // The @CR@, @LF@ and @CRLF@ markers become raw line breaks after the line endings are normalized.
    private static ParserBaselineCase RawLineBreaks(string name, string xml) =>
        Bytes(name, Encoding.UTF8.GetBytes(Normalize(xml)
            .Replace("@CRLF@", "\r\n", StringComparison.Ordinal)
            .Replace("@CR@", "\r", StringComparison.Ordinal)
            .Replace("@LF@", "\n", StringComparison.Ordinal)));

    private static string Normalize(string xml) => xml.ReplaceLineEndings("\n");

    private static string WithConcept(string concept) =>
        Template().Replace("<concept>Synthetic</concept>", concept, StringComparison.Ordinal);

    private static string Defaults(string children, string constraintsAttributes = "") =>
        Template(afterDefinition: $"<constraints{constraintsAttributes}>{ConstraintAttribute("value", "/a", children)}</constraints>");

    private static string ConstraintAttribute(string name, string path, string children) =>
        $"<attributes><rm_attribute_name>{name}</rm_attribute_name>{children}<differential_path>{path}</differential_path></attributes>";

    private static string Default(string content, string valueAttributes = "", string type = "DV_TEXT") =>
        $"<children><default_value xsi:type=\"{type}\"{valueAttributes}>{content}</default_value></children>";

    private static string CodedDefault(string code) =>
        $"<value>x</value><defining_code><terminology_id><value>local</value></terminology_id><code_string>{code}</code_string></defining_code>";

    private static string Header(string rmType, string nodeId) =>
        $"<rm_type_name>{rmType}</rm_type_name>{Occurrences("0", "1")}<node_id>{nodeId}</node_id>";

    private static string Declarations(string prefix, int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $" xmlns:{prefix}{i}=\"urn:test:{prefix}{i}\""));

    private static string ScopedDefault(string constraintsDeclarations, string childrenDeclarations) =>
        Template(afterDefinition:
            $"<constraints{constraintsDeclarations}>" +
            ConstraintAttribute("value", "/a", $"<children {childrenDeclarations}><default_value xsi:type=\"DV_TEXT\"><value>x</value></default_value></children>") +
            "</constraints>");

    // Each default carries the 100 declarations of its ancestor, so a few of them retain more XML than the document has.
    private static string RetainedAgainstDocument(int defaults) =>
        Normalize(Defaults(string.Concat(Enumerable.Repeat(Default("<value>x</value>"), defaults)), Declarations("n", 100)));

    // A skipped metadata element (depth 2) whose innermost nested element is at the given depth.
    private static string SkippedSubtree(int innermostDepth) =>
        "<description>" + string.Concat(Enumerable.Repeat("<deep>", innermostDepth - 2)) +
        string.Concat(Enumerable.Repeat("</deep>", innermostDepth - 2)) + "</description>";

    private static string NestedObjects(int count)
    {
        var content = string.Empty;
        for (var i = count; i >= 1; i--)
        {
            content = Attribute("items", ComplexObject("CLUSTER", $"at{i:D4}", content));
        }

        return content;
    }

    private static string NestedExpression(string elementName, int unaryOperators) =>
        unaryOperators == 0
            ? $"<{elementName} xsi:type=\"EXPR_LEAF\"><type>C_STRING</type><item xsi:type=\"C_STRING\"><pattern>x</pattern></item>" +
              $"<reference_type>constraint</reference_type></{elementName}>"
            : $"<{elementName} xsi:type=\"EXPR_UNARY_OPERATOR\"><type>Boolean</type><operator>2010</operator>" +
              $"<precedence_overridden>false</precedence_overridden>\n{NestedExpression("operand", unaryOperators - 1)}</{elementName}>";

    private static string Slot(string expression) =>
        Attribute(
            "content",
            $"<children xsi:type=\"ARCHETYPE_SLOT\"><rm_type_name>SECTION</rm_type_name>{Occurrences("0", "1")}<node_id>at0001</node_id>" +
            $"<includes>{expression}</includes></children>");

    // default_value is at depth 1; each <n> nests one level deeper.
    private static string NestedDefault(int nestedElements) =>
        $"<default_value xsi:type=\"DV_TEXT\">{string.Concat(Enumerable.Repeat("<n>", nestedElements))}" +
        $"{string.Concat(Enumerable.Repeat("</n>", nestedElements))}</default_value>";
}
