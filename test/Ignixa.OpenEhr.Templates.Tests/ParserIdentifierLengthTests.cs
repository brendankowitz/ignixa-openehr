// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Every OPT identifier the parser keeps (node ids, archetype ids, constraint references, codes, terminology ids,
/// languages, term and binding keys, the codes and terminologies of a template default value, and each segment of an
/// internal reference's target path) is at most 256 UTF-16 code units as written: surrounding whitespace counts, an
/// entity or a CDATA section counts as the characters it decodes to. A longer one is a syntax error at its node, with a
/// fixed reason naming the field and never quoting the identifier. Free text (term text, concept) is not capped.
/// </summary>
public class ParserIdentifierLengthTests
{
    private const int Limit = 256;

    private static readonly string Occ = Occurrences("0", "1");

    /// <summary>Kinds whose identifier is an element's text, with the field the refusal names.</summary>
    private static readonly Dictionary<string, string> ElementKinds = new(StringComparer.Ordinal)
    {
        ["node_id"] = "node_id",
        ["archetype_id"] = "archetype_id",
        ["constraint reference"] = "reference",
        ["template language code"] = "code_string",
        ["template language terminology"] = "terminology_id",
        ["code_list"] = "code_list",
        ["code phrase terminology"] = "terminology_id",
        ["assumed code"] = "code_string",
        ["quantity property code"] = "code_string",
        ["ordinal inline code"] = "code_string",
        ["ordinal inline terminology"] = "terminology_id",
        ["ordinal defining code"] = "code_string",
        ["binding value code"] = "code_string",
        ["default code"] = "code_string",
        ["default terminology"] = "terminology_id",
        ["default ordinal code"] = "code_string",
    };

    /// <summary>Kinds whose identifier is an attribute's value, with the attribute the refusal names.</summary>
    private static readonly Dictionary<string, string> AttributeKinds = new(StringComparer.Ordinal)
    {
        ["term code"] = "code",
        ["term item id"] = "id",
        ["binding terminology"] = "terminology",
        ["binding code"] = "code",
        ["ontology archetype_id"] = "archetype_id",
        ["ontology language"] = "language",
        ["component archetype_id"] = "archetype_id",
        ["ontology term code"] = "code",
    };

    /// <summary>Kinds whose identifier is one segment of an internal reference's target path.</summary>
    private static readonly string[] SegmentKinds = ["target_path attribute", "target_path predicate"];

    public static TheoryData<string, string, int> Accepted()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var (kind, form) in Cases())
        {
            data.Add(kind, form, Limit - 1);
            data.Add(kind, form, Limit);
        }

        return data;
    }

    public static TheoryData<string, string> Refused()
    {
        var data = new TheoryData<string, string>();
        foreach (var (kind, form) in Cases())
        {
            data.Add(kind, form);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public void GivenAnIdentifierUpToTheLimit_WhenParsing_ThenTheTemplateIsRead(string kind, string form, int length)
    {
        var (xml, _) = Opt(kind, Render(kind, form, length));

        Should.NotThrow(() => Fixtures.ParseXml(xml));
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void GivenAnIdentifierOneOverTheLimit_WhenParsing_ThenItIsASyntaxErrorAtItsNodeThatDoesNotQuoteIt(string kind, string form)
    {
        var rendered = Render(kind, form, Limit + 1);
        var (xml, field) = Opt(kind, rendered);

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldBe($"'{field}' exceeds the maximum length of {Limit} characters");
        error.Message.ShouldNotContain(new string(Core(kind), 16));
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, NodeStart(xml, rendered, AttributeKinds.ContainsKey(kind))));
    }

    [Fact]
    public void GivenTheIdentifiersAtTheLimit_WhenParsed_ThenTheyAreKeptAsWrittenOrTrimmed()
    {
        var nodeId = "at" + new string('1', Limit - 2);
        var code = " " + new string('c', Limit - 2) + " ";
        var xml = Template(definitionContent: Attribute("content", ComplexObject("SECTION", nodeId, Attribute("defining_code", CodePhrase("local", code)))));

        var template = Fixtures.ParseXml(xml);

        var section = template.Definition.Children.ShouldHaveSingleItem().Children.ShouldHaveSingleItem();
        section.NodeId.ShouldBe(nodeId);
        var phrase = section.Children.ShouldHaveSingleItem().Children.ShouldHaveSingleItem().ShouldBeOfType<CCodePhrase>();
        phrase.CodeList.ShouldHaveSingleItem().ShouldBe(code.Trim());
    }

    [Fact]
    public void GivenLongFreeText_WhenParsing_ThenItIsNotCapped()
    {
        var text = new string('t', 16 * 1024);
        var xml = Template(termDefinitions: $"<term_definitions code=\"at0000\"><items id=\"text\">{text}</items><items id=\"description\">{text}</items></term_definitions>")
            .Replace("<concept>Synthetic</concept>", $"<concept>{text}</concept>", StringComparison.Ordinal);

        var template = Fixtures.ParseXml(xml);

        template.Concept.ShouldBe(text);
        template.Definition.TermDefinitions["at0000"].Text.ShouldBe(text);
    }

    [Fact]
    public void GivenATemplateIdLongerThanTheIdentifierLimit_WhenParsing_ThenItIsKeptForTheApplicationsByteLimit()
    {
        var templateId = new string('T', 4 * Limit);
        var xml = Template().Replace("<value>synthetic.en.v1</value>", $"<value>{templateId}</value>", StringComparison.Ordinal);

        Fixtures.ParseXml(xml).TemplateId.ShouldBe(templateId);
    }

    [Theory]
    [InlineData("node_id")]
    [InlineData("code_list")]
    [InlineData("constraint reference")]
    [InlineData("target_path attribute")]
    [InlineData("target_path predicate")]
    public void GivenAnIdentifierOfOneAndTwoMebicharsWithASurroundingSpace_WhenTheConstraintsAreRead_ThenTheRefusalCopiesNothingOfIt(string kind)
    {
        // Trimming or concatenating the text would copy the whole identifier; the length is summed from the text nodes first.
        var small = Loaded(Opt(kind, new string(Core(kind), 1024 * 1024) + " ").Xml);
        var large = Loaded(Opt(kind, new string(Core(kind), 2 * 1024 * 1024) + " ").Xml);
        Read(Loaded(Opt(kind, "at1 ").Xml));

        var allocatedSmall = Allocated(() => Read(small));
        var allocatedLarge = Allocated(() => Read(large));

        allocatedSmall.ShouldBeLessThan(64 * 1024);
        (allocatedLarge - allocatedSmall).ShouldBeLessThan(1024);
    }

    [Theory]
    [InlineData("/content[at0001]/", "[at0001]")]
    [InlineData("/content[", "]")]
    [InlineData("/content[at0001", "")]
    [InlineData("/content[at0001]/items[", ",'name']")]
    [InlineData("content/", "")]
    public void GivenAnOverLimitTargetPathPartInAPathThatIsOtherwiseUnusable_WhenParsing_ThenThePartIsStillRefused(string before, string after)
    {
        // The parts are measured as written before the path is split or matched: a malformed path, which the resolver
        // would later report, cannot carry an over-limit attribute or predicate past the parser.
        var xml = Template(definitionContent: Attribute(
            "content",
            ComplexObject("SECTION", "at0001") +
            $"<children xsi:type=\"ARCHETYPE_INTERNAL_REF\"><rm_type_name>SECTION</rm_type_name>{Occ}<node_id />" +
            $"<target_path>{before}{new string('X', Limit + 1)}{after}</target_path></children>"));

        Fixtures.ParseXmlFails(xml).Reason.ShouldBe($"'target_path segment' exceeds the maximum length of {Limit} characters");
    }

    [Fact]
    public void GivenAnOverLimitTargetPathPartInAPathOverTheResolversLengthLimit_WhenParsing_ThenThePartIsStillRefused()
    {
        var longPath = string.Concat(Enumerable.Repeat("/content[at0001]", 300));
        longPath.Length.ShouldBeGreaterThan(4096);

        Fixtures.ParseXmlFails(Reference(longPath + "/" + new string('X', Limit + 1) + "[at0001]")).Reason
            .ShouldBe($"'target_path segment' exceeds the maximum length of {Limit} characters");
        Fixtures.ParseXmlFails(Reference(longPath + "/content[at" + new string('0', Limit - 1) + "]")).Reason
            .ShouldBe($"'target_path segment' exceeds the maximum length of {Limit} characters");
    }

    [Fact]
    public void GivenATargetPathOverTheResolversLengthLimitWhosePartsFit_WhenParsing_ThenItIsReadForTheResolverToReport()
    {
        var longPath = string.Concat(Enumerable.Repeat("/content[at0001]", 300)) + "/" + new string('X', Limit) + "[at" + new string('0', Limit - 2) + "]";

        var reference = Fixtures.ParseXml(Reference(longPath)).Definition.Children.ShouldHaveSingleItem().Children[1]
            .ShouldBeOfType<ArchetypeInternalRef>();

        reference.TargetPath.ShouldBe(longPath);
        reference.TargetSegments.ShouldBeNull();
    }

    private static IEnumerable<(string Kind, string Form)> Cases()
    {
        foreach (var kind in ElementKinds.Keys)
        {
            foreach (var form in new[] { "plain", "padded", "split cdata", "surrogate pairs" })
            {
                yield return (kind, form);
            }
        }

        foreach (var kind in AttributeKinds.Keys)
        {
            foreach (var form in new[] { "plain", "escaped" })
            {
                yield return (kind, form);
            }
        }

        foreach (var kind in SegmentKinds)
        {
            yield return (kind, "plain");
            yield return (kind, "split cdata");
        }

        yield return ("target_path predicate", "padded");
    }

    /// <summary>The character an identifier of <paramref name="kind"/> repeats; a target path's predicate must stay an at-code.</summary>
    private static char Core(string kind) => kind == "target_path predicate" ? '0' : 'X';

    /// <summary>
    /// The XML spelling of an identifier that decodes to <paramref name="length"/> UTF-16 code units in <paramref name="form"/>:
    /// plain, padded with whitespace, split between a text node and a CDATA section, written with surrogate pairs (each
    /// two code units), or containing one escaped <c>&amp;</c>.
    /// </summary>
    private static string Render(string kind, string form, int length)
    {
        var core = Core(kind);
        if (kind == "target_path predicate")
        {
            return form switch
            {
                "plain" => "at" + new string(core, length - 2),
                "padded" => " at" + new string(core, length - 5) + "  ",
                "split cdata" => "at" + new string(core, (length / 2) - 2) + "<![CDATA[" + new string(core, length - (length / 2)) + "]]>",
                _ => throw new ArgumentOutOfRangeException(nameof(form)),
            };
        }

        return form switch
        {
            "plain" => new string(core, length),
            "padded" => " " + new string(core, length - 3) + "  ",
            "split cdata" => new string(core, length / 2) + "<![CDATA[" + new string(core, length - (length / 2)) + "]]>",
            "surrogate pairs" => string.Concat(Enumerable.Repeat("\U0001F600", length / 2)) + new string(core, length % 2),
            "escaped" => new string(core, length - 1) + "&amp;",
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
    }

    /// <summary>The template holding <paramref name="id"/> where <paramref name="kind"/> reads it, and the field its refusal names.</summary>
    private static (string Xml, string Field) Opt(string kind, string id)
    {
        var field = ElementKinds.GetValueOrDefault(kind) ?? AttributeKinds.GetValueOrDefault(kind) ?? "target_path segment";
        var xml = kind switch
        {
            "node_id" => Template(definitionContent: Attribute("content", ComplexObject("SECTION", id))),
            "archetype_id" => Template(definitionContent: Attribute(
                "content",
                $"<children xsi:type=\"C_ARCHETYPE_ROOT\"><rm_type_name>SECTION</rm_type_name>{Occ}<node_id>at0000</node_id>" +
                $"<archetype_id><value>{id}</value></archetype_id></children>")),
            "constraint reference" => Template(definitionContent: Attribute(
                "defining_code",
                $"<children xsi:type=\"CONSTRAINT_REF\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occ}<node_id /><reference>{id}</reference></children>")),
            "template language code" => Template().Replace("<code_string>en</code_string>", $"<code_string>{id}</code_string>", StringComparison.Ordinal),
            "template language terminology" => Template().Replace("<value>ISO_639-1</value>", $"<value>{id}</value>", StringComparison.Ordinal),
            "code_list" => Template(definitionContent: Attribute("defining_code", CodePhrase("local", id))),
            "code phrase terminology" => Template(definitionContent: Attribute("defining_code", CodePhrase(id, "at1"))),
            "assumed code" => Template(definitionContent: Attribute(
                "defining_code",
                $"<children xsi:type=\"C_CODE_PHRASE\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occ}<node_id />" +
                $"<assumed_value>{Phrase("local", id)}</assumed_value><terminology_id><value>local</value></terminology_id></children>")),
            "quantity property code" => Template(definitionContent: Attribute(
                "value",
                $"<children xsi:type=\"C_DV_QUANTITY\"><rm_type_name>DV_QUANTITY</rm_type_name>{Occ}<node_id />" +
                $"<property>{Phrase("openehr", id)}</property></children>")),
            "ordinal inline code" => Ordinal($"<symbol>{Phrase("local", id)}</symbol>"),
            "ordinal inline terminology" => Ordinal($"<symbol>{Phrase(id, "at1")}</symbol>"),
            "ordinal defining code" => Ordinal($"<symbol><value>one</value><defining_code>{Phrase("local", id)}</defining_code></symbol>"),
            "binding value code" => Template(termDefinitions: Binding("SNOMED-CT", "at0000", id)),
            "default code" => Default("DV_CODED_TEXT", $"<value>text</value><defining_code>{Phrase("local", id)}</defining_code>"),
            "default terminology" => Default("DV_CODED_TEXT", $"<value>text</value><defining_code>{Phrase(id, "at1")}</defining_code>"),
            "default ordinal code" => Default("DV_ORDINAL", $"<value>1</value><symbol><value>one</value><defining_code>{Phrase("local", id)}</defining_code></symbol>"),
            "term code" => Template(termDefinitions: $"<term_definitions code=\"{id}\"><items id=\"text\">Synthetic</items></term_definitions>"),
            "term item id" => Template(termDefinitions: $"<term_definitions code=\"at0000\"><items id=\"{id}\">Synthetic</items></term_definitions>"),
            "binding terminology" => Template(termDefinitions: Binding(id, "at0000", "123")),
            "binding code" => Template(termDefinitions: Binding("SNOMED-CT", id, "123")),
            "ontology archetype_id" => Template(afterDefinition: Ontology("ontology", id, "en", "at0000")),
            "ontology language" => Template(afterDefinition: Ontology("ontology", RootArchetypeId, id, "at0000")),
            "component archetype_id" => Template(afterDefinition: Ontology("component_ontologies", id, "en", "at0000")),
            "ontology term code" => Template(afterDefinition: Ontology("component_ontologies", RootArchetypeId, "en", id)),
            "target_path attribute" => Reference($"/{id}[at0001]"),
            "target_path predicate" => Reference($"/content[{id}]"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return (xml, field);
    }

    private static string Phrase(string terminology, string code) =>
        $"<terminology_id><value>{terminology}</value></terminology_id><code_string>{code}</code_string>";

    private static string CodePhrase(string terminology, string code) =>
        $"<children xsi:type=\"C_CODE_PHRASE\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occ}<node_id />" +
        $"<terminology_id><value>{terminology}</value></terminology_id><code_list>{code}</code_list></children>";

    private static string Ordinal(string symbol) => Template(definitionContent: Attribute(
        "value",
        $"<children xsi:type=\"C_DV_ORDINAL\"><rm_type_name>DV_ORDINAL</rm_type_name>{Occ}<node_id />" +
        $"<list><value>1</value>{symbol}</list></children>"));

    private static string Binding(string terminology, string code, string value) =>
        $"<term_bindings terminology=\"{terminology}\"><items code=\"{code}\"><value>{Phrase("SNOMED-CT", value)}</value></items></term_bindings>";

    private static string Ontology(string element, string archetypeId, string language, string code) =>
        $"<{element} archetype_id=\"{archetypeId}\"><term_definitions language=\"{language}\">" +
        $"<items code=\"{code}\"><items id=\"text\">Synthetic</items></items></term_definitions></{element}>";

    private static string Default(string type, string content) => Template(afterDefinition:
        "<constraints><attributes><rm_attribute_name>value</rm_attribute_name>" +
        $"<children><default_value xsi:type=\"{type}\">{content}</default_value></children>" +
        "<differential_path>/content[at0001]</differential_path></attributes></constraints>");

    private static string Reference(string targetPath) => Template(definitionContent: Attribute(
        "content",
        ComplexObject("SECTION", "at0001") +
        $"<children xsi:type=\"ARCHETYPE_INTERNAL_REF\"><rm_type_name>SECTION</rm_type_name>{Occ}<node_id />" +
        $"<target_path>{targetPath}</target_path></children>"));

    /// <summary>The index the refusal is positioned at: the <c>&lt;</c> of the identifier's element, or the space before its attribute.</summary>
    private static int NodeStart(string xml, string rendered, bool attribute)
    {
        var at = xml.IndexOf(rendered, StringComparison.Ordinal);
        return attribute ? xml.LastIndexOf(' ', at) : xml.LastIndexOf('<', at);
    }

    /// <summary>The template's document, loaded and indexed as the parser does before it reads the constraints.</summary>
    private static XElement Loaded(string xml)
    {
        var document = XDocument.Parse(xml, LoadOptions.SetLineInfo);
        ParseScope.Build(document, new DiagnosticBudget());
        return document.Root!.Element(XName.Get("definition", V1))!;
    }

    private static void Read(XElement definition)
    {
        try
        {
            ConstraintReader.ReadDefinition(definition, []);
        }
        catch (OperationalTemplateParseException)
        {
            // The refusal is what is measured.
        }
    }

    /// <summary>The fewest bytes <paramref name="action"/> allocated on this thread over five runs.</summary>
    private static long Allocated(Action action)
    {
        var fewest = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            action();
            fewest = Math.Min(fewest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return fewest;
    }
}
