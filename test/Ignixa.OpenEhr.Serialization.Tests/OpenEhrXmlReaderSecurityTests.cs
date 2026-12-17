// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Canonical XML is untrusted input: DTDs, entities and XInclude are refused, documents are budgeted, and every error is a
/// fixed message that quotes none of the input.
/// </summary>
public class OpenEhrXmlReaderSecurityTests
{
    private const string Namespaces = "xmlns=\"http://schemas.openehr.org/v2\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";
    private const string Malformed = "The XML is not well-formed, or uses a DTD or entity reference, which is not allowed";

    public static TheoryData<string, string, string> ForbiddenMarkup()
    {
        var undeclaredEntity = $"<dv_text {Namespaces}><value>&secretEntity;</value></dv_text>";
        var mismatchedEndTag = $"<dv_text {Namespaces}><value>secretValue</valu></dv_text>";

        // DTD errors carry no location from XmlReader; parser errors carry the 1-based position of the offending name.
        return new()
        {
            { "DOCTYPE with an internal subset", $"<!DOCTYPE dv_text [<!ELEMENT dv_text ANY>]><dv_text {Namespaces}><value>x</value></dv_text>", $"{Malformed} at /." },
            {
                // Refused because it is a DTD; that no resolver is configured either is pinned separately below.
                "external entity",
                $"<!DOCTYPE dv_text [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]><dv_text {Namespaces}><value>&xxe;</value></dv_text>",
                $"{Malformed} at /."
            },
            {
                "billion laughs",
                "<!DOCTYPE lolz [<!ENTITY lol \"lol\"><!ENTITY lol2 \"&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;\">"
                + "<!ENTITY lol3 \"&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;\">]>"
                + $"<dv_text {Namespaces}><value>&lol3;</value></dv_text>",
                $"{Malformed} at /."
            },
            {
                "undeclared entity reference", undeclaredEntity,
                $"{Malformed} at /. Line 1, position {undeclaredEntity.IndexOf("secretEntity", StringComparison.Ordinal) + 1}."
            },
            {
                "mismatched end tag", mismatchedEndTag,
                $"{Malformed} at /. Line 1, position {mismatchedEndTag.IndexOf("</valu>", StringComparison.Ordinal) + 3}."
            },
            { "no root element", string.Empty, $"{Malformed} at /." },
        };
    }

    [Theory]
    [MemberData(nameof(ForbiddenMarkup))]
    public void GivenForbiddenOrMalformedMarkup_WhenRead_ThenTheCompleteMessageIsTheFixedReasonAndLocation(string caseName, string xml, string message)
    {
        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(xml), caseName);

        error.Message.ShouldBe(message, caseName);
        error.Reason.ShouldBe(Malformed, caseName);
        error.XmlPath.ShouldBe("/", caseName);
        error.InnerException.ShouldBeNull(caseName);
    }

    [Fact]
    public void GivenTheParserSettingsWithDtdProcessingForcedOn_WhenAnExternalEntityIsReferenced_ThenNoResolverFetchesIt()
    {
        // Pins XmlResolver = null independently of DtdProcessing.Prohibit: with the DTD let through, only the missing resolver
        // keeps the entity's file unread. The control shows that a resolver would read it, so the check is not vacuous.
        var secretFile = Path.Combine(Path.GetTempPath(), $"openehr-xxe-{Guid.NewGuid():N}.txt");
        File.WriteAllText(secretFile, "resolver-secret-5c9b");
        try
        {
            var xml = $"<!DOCTYPE v [<!ENTITY xxe SYSTEM \"{new Uri(secretFile).AbsoluteUri}\">]><v>&xxe;</v>";
            var settings = OpenEhrXml.CreateReaderSettings(OpenEhrXmlReaderOptions.Default);
            settings.DtdProcessing = DtdProcessing.Parse;

            var withoutResolver = LoadText(xml, settings);
            settings.XmlResolver = new XmlUrlResolver();
            var withResolver = LoadText(xml, settings);

            withoutResolver.ShouldNotContain("resolver-secret-5c9b");
            withResolver.ShouldContain("resolver-secret-5c9b");
        }
        finally
        {
            File.Delete(secretFile);
        }
    }
    [Fact]
    public void GivenAnUndeclaredEntityOnTheSecondLineOfAStream_WhenRead_ThenTheMalformedErrorCarriesItsLinePosition()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes($"<?xml version=\"1.0\"?>\n<dv_text {Namespaces}><value>&secret;</value></dv_text>"));

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(stream));

        error.Reason.ShouldBe(Malformed);
        error.LineNumber.ShouldBe(2);
        error.Message.ShouldBe($"{Malformed} at /. Line 2, position {error.LinePosition}.");
    }

    [Fact]
    public void GivenADoctype_WhenRead_ThenTheMalformedErrorHasNoLocationBecauseTheParserReportsNone()
    {
        // XmlReader raises "DTD is prohibited" without a line or position; the error says nothing rather than guess.
        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>($"<?xml version=\"1.0\"?>\n<!DOCTYPE dv_text>\n<dv_text {Namespaces}/>"));

        error.Reason.ShouldBe(Malformed);
        error.LineNumber.ShouldBe(0);
        error.Message.ShouldBe($"{Malformed} at /.");
    }

    [Fact]
    public void GivenAnUnpairedSurrogateInAString_WhenRead_ThenItIsMalformedAndNotQuoted()
    {
        // Built here rather than as theory data, which xUnit would serialize with U+FFFD in place of the surrogate.
        var xml = $"<dv_text {Namespaces}><value>a" + '\uD800' + "</value></dv_text>";

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(xml));

        error.Reason.ShouldBe(Malformed);
        error.Message.ShouldNotContain("\uD800");
    }

    [Fact]
    public void GivenInvalidUtf8InAStream_WhenRead_ThenItIsMalformed()
    {
        using var stream = new MemoryStream([.. Encoding.UTF8.GetBytes($"<dv_text {Namespaces}><value>"), 0xC3, 0x28, .. Encoding.UTF8.GetBytes("</value></dv_text>")]);

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(stream));

        error.Reason.ShouldBe(Malformed);
    }

    [Fact]
    public void GivenAStreamWhoseEncodingSignatureIsUnsupported_WhenTheParserIsCreated_ThenItIsTheMalformedError()
    {
        // 4C 6F A7 94 is the EBCDIC signature of "<?xm": XmlReader.Create detects it and fails before the first Read.
        using var stream = new MemoryStream([0x4C, 0x6F, 0xA7, 0x94, .. Encoding.ASCII.GetBytes("secretBytes")]);

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(stream));

        error.Message.ShouldBe($"{Malformed} at /. Line 1, position 1.");
        error.InnerException.ShouldBeNull();
    }

    [Fact]
    public void GivenMultibyteText_WhenItsBytesButNotItsCharactersExceedTheBudget_ThenTheStreamIsRejectedAndTheStringAccepted()
    {
        // 1,000 two-byte characters: the budget sits between the character count and the byte count.
        var xml = $"<dv_text {Namespaces}><value>{new string('é', 1000)}</value></dv_text>";
        var bytes = Encoding.UTF8.GetBytes(xml);
        var options = new OpenEhrXmlReaderOptions { MaxDocumentSize = xml.Length };
        using var stream = new MemoryStream(bytes);

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(stream, options));
        var fromString = OpenEhrXml.Deserialize<DvText>(xml, options);

        bytes.Length.ShouldBeGreaterThan(xml.Length);
        error.Message.ShouldBe($"The document is larger than the maximum of {xml.Length} bytes at /.");
        fromString.Value.ShouldBe(new string('é', 1000));
    }

    [Fact]
    public void GivenReaderOptions_WhenTheParserSettingsAreCreated_ThenTheyBoundDecodedCharactersAndRefuseDtds()
    {
        // String and stream input share these settings; for streams the byte counter applies as well.
        var settings = OpenEhrXml.CreateReaderSettings(new OpenEhrXmlReaderOptions { MaxDocumentSize = 12_345 });

        settings.MaxCharactersInDocument.ShouldBe(12_345);
        settings.DtdProcessing.ShouldBe(DtdProcessing.Prohibit);
        settings.CloseInput.ShouldBeFalse();
    }

    [Fact]
    public void GivenAnXIncludeElement_WhenRead_ThenItIsRejectedAsAForeignElementWithoutQuotingIt()
    {
        var xml = $"<dv_text {Namespaces}><xi:include xmlns:xi=\"http://www.w3.org/2001/XInclude\" href=\"file:///etc/passwd\"/><value>x</value></dv_text>";

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(xml));

        error.Message.ShouldBe($"An element is not in the document's openEHR namespace at /dv_text. Line 1, position {error.LinePosition}.");
        error.Message.ShouldNotContain("include");
        error.Message.ShouldNotContain("passwd");
    }

    [Fact]
    public void GivenNestingOf256Elements_WhenRead_ThenItIsAccepted()
    {
        var cluster = OpenEhrXml.Deserialize<Cluster>(NestedClusters(256));

        var depth = 1;
        for (var current = cluster; current.Items is [Cluster next]; current = next)
        {
            depth++;
        }

        depth.ShouldBe(256);
    }

    [Fact]
    public void GivenNestingOf257Elements_WhenRead_ThenTheBudgetErrorIsRaisedAtTheOffendingElement()
    {
        var xml = NestedClusters(257);

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<Cluster>(xml));

        error.Reason.ShouldBe("The maximum depth of 256 elements is exceeded");
        error.XmlPath.ShouldBe("/");
        error.LineNumber.ShouldBe(1);
        error.LinePosition.ShouldBe(xml.LastIndexOf("<items", StringComparison.Ordinal) + 2);
    }

    [Fact]
    public void GivenMoreElementsThanTheBudget_WhenRead_ThenTheBudgetErrorIsRaised()
    {
        var xml = $"<dv_text {Namespaces}><value>x</value><formatting>f</formatting><hyperlink><value>u</value></hyperlink></dv_text>";
        var options = new OpenEhrXmlReaderOptions { MaxElements = 4 };

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(xml, options));
        var withinBudget = OpenEhrXml.Deserialize<DvText>(xml, new OpenEhrXmlReaderOptions { MaxElements = 5 });

        error.Message.ShouldBe($"The document has more than the maximum of 4 elements at /. Line 1, position {error.LinePosition}.");
        withinBudget.Hyperlink.ShouldNotBeNull().Value.ShouldBe("u");
    }

    [Fact]
    public void GivenAnElementWithMoreAttributesThanTheFixedLimit_WhenRead_ThenTheBudgetErrorIsRaisedBeforeTheyAreMaterialized()
    {
        // The root already carries two namespace declarations; every attribute counts, declarations included.
        var atTheLimit = ElementWithDeclarations(62);
        var overTheLimit = ElementWithDeclarations(63);

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(overTheLimit));

        OpenEhrXml.Deserialize<DvText>(atTheLimit).Value.ShouldBe("x");
        error.Message.ShouldBe("An element has more than the maximum of 64 XML attributes at /. Line 1, position 2.");
    }

    [Fact]
    public void GivenMoreAttributesThanTheDocumentBudget_WhenRead_ThenTheBudgetErrorIsRaised()
    {
        // Three attributes on the root (two declarations and archetype_node_id), and xsi:type on name.
        var xml = $"<element {Namespaces} archetype_node_id=\"at1\"><name xsi:type=\"DV_TEXT\"><value>x</value></name></element>";

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<Element>(xml, new OpenEhrXmlReaderOptions { MaxAttributes = 3 }));
        var read = OpenEhrXml.Deserialize<Element>(xml, new OpenEhrXmlReaderOptions { MaxAttributes = 4 });

        error.Message.ShouldBe($"The document has more than the maximum of 3 XML attributes at /. Line 1, position {xml.IndexOf("<name", StringComparison.Ordinal) + 2}.");
        read.Name.ShouldNotBeNull().Value.ShouldBe("x");
    }

    [Fact]
    public void GivenMoreTextAndCdataNodesThanTheBudget_WhenRead_ThenTheBudgetErrorIsRaised()
    {
        // value holds three nodes: text, CDATA, text.
        var xml = $"<dv_text {Namespaces}><value>a<![CDATA[b]]>c</value></dv_text>";

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(xml, new OpenEhrXmlReaderOptions { MaxTextNodes = 2 }));
        var read = OpenEhrXml.Deserialize<DvText>(xml, new OpenEhrXmlReaderOptions { MaxTextNodes = 3 });

        error.Reason.ShouldBe("The document has more than the maximum of 2 text, CDATA or whitespace nodes");
        error.XmlPath.ShouldBe("/");
        error.LineNumber.ShouldBe(1);
        read.Value.ShouldBe("abc");
    }

    [Fact]
    public void GivenTheDefaultOptions_WhenInspected_ThenTheAttributeAndTextNodeBudgetsAreGenerous()
    {
        OpenEhrXmlReaderOptions.Default.MaxAttributes.ShouldBe(1_000_000);
        OpenEhrXmlReaderOptions.Default.MaxTextNodes.ShouldBe(2_000_000);
        Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrXmlReaderOptions { MaxAttributes = 0 });
        Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrXmlReaderOptions { MaxTextNodes = 0 });
    }

    [Fact]
    public void GivenManyNamespaceDeclarationsInScopeOfManyPrefixedXsiTypes_WhenRead_ThenTheCostStaysLinear()
    {
        // 200 nested clusters each declare 60 unused prefixes (12,000 in scope at the bottom) and the prefix of the 100,000
        // typed elements below them is declared on the root. Resolving each prefix by walking the ancestors' attributes would
        // cost 100,000 x 12,000 comparisons; a scoped map resolves each in constant time.
        var heavy = PrefixedTypesUnderDeclarations(declarationsPerAncestor: 60);
        var light = PrefixedTypesUnderDeclarations(declarationsPerAncestor: 0);
        OpenEhrXml.Deserialize<Cluster>(PrefixedTypesUnderDeclarations(declarationsPerAncestor: 1, ancestors: 2, typedElements: 10));

        var lightTime = Time(() => OpenEhrXml.Deserialize<Cluster>(light));
        var heavyTime = Time(() => OpenEhrXml.Deserialize<Cluster>(heavy));

        heavyTime.ShouldBeLessThan((lightTime * 4) + TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void GivenAShadowedPrefix_WhenAnXsiTypeUsesIt_ThenTheNearestDeclarationWins()
    {
        // p means another namespace on the root and the openEHR namespace on the element itself; q the reverse.
        var xml = $"<cluster {Namespaces} xmlns:p=\"urn:other\" xmlns:q=\"http://schemas.openehr.org/v2\" archetype_node_id=\"at0\">"
            + "<items xmlns:p=\"http://schemas.openehr.org/v2\" xsi:type=\"p:ELEMENT\" archetype_node_id=\"at1\"/>"
            + "<items xmlns:q=\"urn:other\" xsi:type=\"q:ELEMENT\" archetype_node_id=\"at2\"/></cluster>";

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<Cluster>(xml));

        error.Reason.ShouldBe("The xsi:type is in neither the document's openEHR namespace nor the XML Schema namespace");
        error.XmlPath.ShouldBe("/cluster/items[1]");
    }

    [Fact]
    public void GivenAPrefixDeclaredOnASiblingOnly_WhenAnXsiTypeUsesIt_ThenItIsUndeclared()
    {
        var xml = $"<cluster {Namespaces} archetype_node_id=\"at0\">"
            + "<items xmlns:p=\"http://schemas.openehr.org/v2\" xsi:type=\"p:ELEMENT\" archetype_node_id=\"at1\"/>"
            + "<items xsi:type=\"p:ELEMENT\" archetype_node_id=\"at2\"/></cluster>";

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<Cluster>(xml));

        error.Reason.ShouldBe("The xsi:type prefix is not declared");
        error.XmlPath.ShouldBe("/cluster/items[1]");
    }

    [Fact]
    public void GivenWhitespaceHeavyBase64_WhenRead_ThenItDecodesWithoutAllocatingPerFragment()
    {
        // One million base64 characters, each followed by whitespace: splitting on whitespace would allocate a million strings.
        const int Groups = 250_000;
        var xml = $"<dv_multimedia {Namespaces}><data>" + string.Concat(Enumerable.Repeat("A \tA\r\nA A\n", Groups)) + "</data><size>1</size></dv_multimedia>";
        OpenEhrXml.Deserialize<DvMultimedia>($"<dv_multimedia {Namespaces}><data>A A A A</data><size>1</size></dv_multimedia>");

        var before = GC.GetAllocatedBytesForCurrentThread();
        var multimedia = OpenEhrXml.Deserialize<DvMultimedia>(xml);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        multimedia.Data.ShouldNotBeNull().Length.ShouldBe(Groups * 3);
        allocated.ShouldBeLessThan(xml.Length * 2L * 6, $"allocated {allocated} bytes for {xml.Length} characters");
    }

    [Fact]
    public void GivenAStringLongerThanTheBudget_WhenRead_ThenItIsRejectedBeforeParsing()
    {
        var xml = $"<dv_text {Namespaces}><value>x</value></dv_text>";

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(xml, new OpenEhrXmlReaderOptions { MaxDocumentSize = xml.Length - 1 }));
        var atTheLimit = OpenEhrXml.Deserialize<DvText>(xml, new OpenEhrXmlReaderOptions { MaxDocumentSize = xml.Length });

        error.Message.ShouldBe($"The document is longer than the maximum of {xml.Length - 1} characters at /.");
        atTheLimit.Value.ShouldBe("x");
    }

    [Fact]
    public void GivenAStreamLargerThanTheBudget_WhenRead_ThenTheBudgetErrorPropagatesUnchanged()
    {
        var bytes = Encoding.UTF8.GetBytes($"<dv_text {Namespaces}><value>{new string('x', 10_000)}</value></dv_text>");
        using var tooLarge = new MemoryStream(bytes);
        using var atTheLimit = new MemoryStream(bytes);

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<DvText>(tooLarge, new OpenEhrXmlReaderOptions { MaxDocumentSize = bytes.Length - 1 }));
        var read = OpenEhrXml.Deserialize<DvText>(atTheLimit, new OpenEhrXmlReaderOptions { MaxDocumentSize = bytes.Length });

        error.Message.ShouldBe($"The document is larger than the maximum of {bytes.Length - 1} bytes at /.");
        read.Value.ShouldNotBeNull().Length.ShouldBe(10_000);
    }

    public static TheoryData<string, string, string, string> InputThatMustNotBeQuoted() => new()
    {
        { "unknown element", $"<dv_text {Namespaces}><secretElement/></dv_text>", "DV_TEXT", "secretElement" },
        { "unknown xsi:type", $"<element {Namespaces} archetype_node_id=\"at1\"><value xsi:type=\"SECRET_TYPE\"/></element>", "ELEMENT", "SECRET_TYPE" },
        { "xsi:nil", $"<element {Namespaces} archetype_node_id=\"at1\"><name xsi:nil=\"secretNil\"/></element>", "ELEMENT", "secretNil" },
        { "unknown attribute", $"<dv_text {Namespaces} secretAttribute=\"secretValue\"/>", "DV_TEXT", "secret" },
        { "bad value", $"<dv_boolean {Namespaces}><value>secretValue</value></dv_boolean>", "DV_BOOLEAN", "secretValue" },
        { "duplicate hash key", $"<translation_details {Namespaces}><author id=\"secretKey\">a</author><author id=\"secretKey\">b</author></translation_details>", "TRANSLATION_DETAILS", "secretKey" },
        { "foreign root", "<secretRoot xmlns=\"urn:secret\"/>", "COMPOSITION", "secret" },
    };

    [Theory]
    [MemberData(nameof(InputThatMustNotBeQuoted))]
    public void GivenAnInvalidDocument_WhenRead_ThenTheMessageQuotesNoInput(string caseName, string xml, string rmTypeName, string secret)
    {
        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize(xml, rmTypeName), caseName);

        error.Message.ShouldNotContain(secret, Case.Insensitive, caseName);
        error.InnerException.ShouldBeNull(caseName);
    }

    /// <summary>
    /// A CLUSTER document: <paramref name="ancestors"/> nested clusters, each declaring <paramref name="declarationsPerAncestor"/>
    /// unused prefixes, around <paramref name="typedElements"/> elements typed <c>oe:ELEMENT</c> with <c>oe</c> declared on the root.
    /// </summary>
    private static string PrefixedTypesUnderDeclarations(int declarationsPerAncestor, int ancestors = 200, int typedElements = 100_000)
    {
        var xml = new StringBuilder($"<cluster {Namespaces} xmlns:oe=\"http://schemas.openehr.org/v2\" archetype_node_id=\"at0\">");
        for (var level = 0; level < ancestors; level++)
        {
            xml.Append("<items xsi:type=\"CLUSTER\" archetype_node_id=\"at1\"");
            for (var i = 0; i < declarationsPerAncestor; i++)
            {
                xml.Append(CultureInfo.InvariantCulture, $" xmlns:p{i}=\"urn:p{level}.{i}\"");
            }

            xml.Append('>');
        }

        for (var i = 0; i < typedElements; i++)
        {
            xml.Append("<items xsi:type=\"oe:ELEMENT\" archetype_node_id=\"at2\"/>");
        }

        xml.Insert(xml.Length, string.Concat(Enumerable.Repeat("</items>", ancestors)));
        return xml.Append("</cluster>").ToString();
    }

    private static TimeSpan Time(System.Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        action();
        return stopwatch.Elapsed;
    }

    /// <summary>The text a parser with <paramref name="settings"/> reads from <paramref name="xml"/>, or the empty string when it refuses it.</summary>
    private static string LoadText(string xml, XmlReaderSettings settings)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            return XDocument.Load(reader).Root!.Value;
        }
        catch (XmlException)
        {
            return string.Empty;
        }
    }
    /// <summary>A DV_TEXT document whose root carries <paramref name="declarations"/> namespace declarations besides its own two.</summary>
    private static string ElementWithDeclarations(int declarations) =>
        $"<dv_text {Namespaces}"
        + string.Concat(Enumerable.Range(0, declarations).Select(i => $" xmlns:p{i}=\"urn:p{i}\""))
        + "><value>x</value></dv_text>";

    /// <summary>A CLUSTER document whose items nest to <paramref name="depth"/> elements, the root being level 1.</summary>
    private static string NestedClusters(int depth) =>
        $"<cluster {Namespaces} archetype_node_id=\"at0\">"
        + string.Concat(Enumerable.Repeat("<items xsi:type=\"CLUSTER\" archetype_node_id=\"at1\">", depth - 1))
        + string.Concat(Enumerable.Repeat("</items>", depth - 1))
        + "</cluster>";
}
