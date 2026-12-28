// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The parser's own XML tree against LINQ to XML, the tree it replaces, over every document of the parser baseline: both
/// read through the parser's reader settings, they hold the same nodes with the same names, values and line information,
/// and every element, written with the namespace declarations it inherits, is written to the byte as LINQ to XML wrote a
/// detached copy of it.
/// </summary>
public class TemplateXmlTreeTests
{
    private static readonly XmlWriterSettings WriterSettings = new() { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize };

    public static TheoryData<string> Cases => ParserBaselineCases.NameData;

    [Theory]
    [MemberData(nameof(Cases))]
    public void GivenABaselineDocument_WhenBuilt_ThenTheTreeMatchesLinqToXmlNodeForNode(string name)
    {
        var (expected, actual) = LoadBoth(name);
        if (expected is null)
        {
            return;
        }

        var mismatches = new List<string>();
        Compare(expected, actual!, "/", mismatches);

        mismatches.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void GivenABaselineDocument_WhenEachElementIsWrittenWithItsInheritedDeclarations_ThenTheXmlIsLinqToXmls(string name)
    {
        var (expected, actual) = LoadBoth(name);
        if (expected is null)
        {
            return;
        }

        WrittenMismatches(expected, actual!).ShouldBeEmpty();
    }

    // Prefix choices no baseline document exercises: the most recent declaration of a namespace is passed over when a later
    // declaration rebinds its prefix (the default one included), and an explicit declaration of the xml prefix.
    [Theory]
    [InlineData("<r xmlns:q='urn:x'><a xmlns:p='urn:x'><b xmlns:p='urn:y' q:attr='1'><q:c p:d='2'/></b></a></r>")]
    [InlineData("<r xmlns:q='urn:x' xmlns='urn:x'><a xmlns=''><q:b q:c='1'/><d/></a><e/></r>")]
    [InlineData("<r xmlns='urn:x'><a xmlns:p='urn:x'><b xmlns='urn:y'><p:c/><c/></b></a></r>")]
    [InlineData("<r xmlns:p='urn:x'><a xmlns:p='urn:y' xmlns:q='urn:x'><p:b/><q:b p:c='1' q:c='2'/></a></r>")]
    [InlineData("<r xmlns:xml='http://www.w3.org/XML/1998/namespace' xml:lang='en'><a xml:space='preserve'> </a></r>")]
    [InlineData("<r xmlns:p='urn:&#97;' xmlns:q='urn:a'><p:x/></r>")]
    [InlineData("<r xmlns:a='urn:x' xmlns:b='urn:x' xmlns='urn:x'><s xmlns:a='urn:y'><t xmlns:b='urn:y' xmlns=''><b:c a:d='1'/><x:d xmlns:x='urn:x' b:e='2'/></t><b:e a:f='3'/><e2/></s><a:g b:h='4'/><i/></r>")]
    public void GivenRedeclaredPrefixes_WhenEachElementIsWrittenWithItsInheritedDeclarations_ThenTheXmlIsLinqToXmls(string xml)
    {
        var expected = XDocument.Parse(xml, LoadOptions.SetLineInfo).Root!;
        var actual = TemplateXml.Parse(xml);

        WrittenMismatches(expected, actual).ShouldBeEmpty();
    }

    private static List<string> WrittenMismatches(XElement expected, TemplateXmlElement actual)
    {
        var mismatches = new List<string>();
        var pending = new Stack<(XElement Expected, TemplateXmlElement Actual, TemplateXmlElement[] Ancestors)>();
        pending.Push((expected, actual, []));
        while (pending.TryPop(out var next))
        {
            var written = Written(next.Actual, next.Ancestors);
            var reference = Reference(next.Expected);
            if (written != reference)
            {
                mismatches.Add($"line {((IXmlLineInfo)next.Expected).LineNumber}: {written} != {reference}");
            }

            TemplateXmlElement[] ancestors = [next.Actual, .. next.Ancestors];
            foreach (var (child, built) in next.Expected.Elements().Zip(next.Actual.Elements()))
            {
                pending.Push((child, built, ancestors));
            }
        }

        return mismatches;
    }

    [Fact]
    public void GivenRepeatedNamespaceNames_WhenBuilt_ThenEachIsOneInstance()
    {
        var root = TemplateXml.Parse("<r xmlns:p='urn:a'><c xmlns:q='urn:a' xmlns='urn:a'><q:e q:f='1'/><g/></c></r>");
        var c = root.Elements().Single();
        var e = c.Elements().First();
        var atom = root.Attributes.Single().Value;

        c.Attributes.ShouldAllBe(declaration => ReferenceEquals(declaration.Value, atom));
        ReferenceEquals(e.NamespaceUri, atom).ShouldBeTrue();
        ReferenceEquals(e.Attributes.Single().NamespaceUri, atom).ShouldBeTrue();
        ReferenceEquals(c.Elements().Last().NamespaceUri, atom).ShouldBeTrue();
    }

    [Fact]
    public void GivenAReaderWithoutLineInformation_WhenBuilding_ThenItIsRefusedBeforeReading()
    {
        // LINQ to XML merged adjacent text nodes when it had no line information; the tree never needs to.
        using var reader = new XDocument(new XElement("a", "x")).CreateReader();

        Should.Throw<ArgumentException>(() => TemplateXmlBuilder.Load(reader)).ParamName.ShouldBe("reader");
        reader.ReadState.ShouldBe(ReadState.Initial);
    }

    // Both trees, or neither when the reader refuses the document, in which case both refusals must be the same.
    private static (XElement? Expected, TemplateXmlElement? Actual) LoadBoth(string name)
    {
        var @case = ParserBaselineCases.Get(name);
        var (expected, expectedError) = Load(@case, reader => XDocument.Load(reader, LoadOptions.SetLineInfo).Root!);
        var (actual, actualError) = Load(@case, TemplateXmlBuilder.Load);

        actualError.ShouldBe(expectedError);
        return (expected, actual);
    }

    private static (T? Root, string? Error) Load<T>(ParserBaselineCase @case, Func<XmlReader, T> build)
        where T : class
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            CloseInput = false,
            MaxCharactersInDocument = @case.MaxCharactersInDocument,
        };
        using var stream = @case.Open();
        try
        {
            using var reader = XmlReader.Create(stream, settings);
            using var limited = new DepthLimitedXmlReader(reader, new DiagnosticBudget());
            return (build(limited), null);
        }
        catch (Exception e) when (e is XmlException or OperationalTemplateParseException)
        {
            return (null, $"{e.GetType().Name}: {e.Message}");
        }
    }

    private static void Compare(XElement expected, TemplateXmlElement actual, string path, List<string> mismatches)
    {
        path = $"{path}{expected.Name.LocalName}@{Location(expected)}/";
        Check(path, "name", $"{expected.Name.NamespaceName}|{expected.Name.LocalName}", $"{actual.NamespaceUri}|{actual.LocalName}", mismatches);
        Check(path, "location", Location(expected), $"{actual.Line}:{actual.Position}", mismatches);
        Check(path, "empty", expected.IsEmpty.ToString(), actual.IsEmpty.ToString(), mismatches);
        Check(path, "value", expected.Value, actual.Value, mismatches);
        Check(
            path,
            "attributes",
            string.Join(" ", expected.Attributes().Select(a => $"{a.Name.NamespaceName}|{a.Name.LocalName}={a.Value}@{Location(a)}:{a.IsNamespaceDeclaration}")),
            string.Join(" ", actual.Attributes.Select(a => $"{a.NamespaceUri}|{a.LocalName}={a.Value}@{a.Line}:{a.Position}:{a.IsNamespaceDeclaration}")),
            mismatches);
        var nodes = expected.Nodes().ToList();
        Check(path, "node count", nodes.Count.ToString(CultureInfo.InvariantCulture), actual.Children.Length.ToString(CultureInfo.InvariantCulture), mismatches);
        foreach (var (node, child) in nodes.Zip(actual.Children))
        {
            if (node is XElement element && child is TemplateXmlElement built)
            {
                Compare(element, built, path, mismatches);
            }
            else
            {
                Check(path, "node", Describe(node), Describe(child), mismatches);
            }
        }
    }

    private static string Describe(XNode node) => node switch
    {
        XCData cdata => $"cdata {cdata.Value}@{Location(cdata)}",
        XText text => $"text {text.Value}@{Location(text)}",
        XComment comment => $"comment {comment.Value}@{Location(comment)}",
        XProcessingInstruction instruction => $"pi {instruction.Target} {instruction.Data}@{Location(instruction)}",
        _ => $"other {node.NodeType}",
    };

    private static string Describe(TemplateXmlNode node) => node switch
    {
        TemplateXmlText { IsCData: true } cdata => $"cdata {cdata.Value}@{cdata.Line}:{cdata.Position}",
        TemplateXmlText text => $"text {text.Value}@{text.Line}:{text.Position}",
        TemplateXmlComment comment => $"comment {comment.Value}@{comment.Line}:{comment.Position}",
        TemplateXmlProcessingInstruction instruction => $"pi {instruction.Target} {instruction.Data}@{instruction.Line}:{instruction.Position}",
        _ => $"other {node.GetType().Name}",
    };

    private static string Location(IXmlLineInfo node) => $"{node.LineNumber}:{node.LinePosition}";

    private static void Check(string path, string what, string expected, string actual, List<string> mismatches)
    {
        if (expected != actual)
        {
            mismatches.Add($"{path} {what}: '{actual}' != '{expected}'");
        }
    }

    // The element written with the declarations of its ancestors, nearest first and in attribute order, that it does not
    // declare itself, as the parser makes a retained default value self-contained.
    private static string Written(TemplateXmlElement element, TemplateXmlElement[] ancestors)
    {
        var declared = element.Attributes.Where(a => a.IsNamespaceDeclaration).Select(a => (a.NamespaceUri, a.LocalName)).ToHashSet();
        var appended = ancestors
            .SelectMany(ancestor => ancestor.Attributes)
            .Where(a => a.IsNamespaceDeclaration && declared.Add((a.NamespaceUri, a.LocalName)))
            .ToImmutableArray();
        return Write(writer => TemplateXmlWriter.WriteElement(writer, element, appended));
    }

    // LINQ to XML's own: a detached copy with the inherited declarations added, written by XElement.WriteTo.
    private static string Reference(XElement element)
    {
        var copy = new XElement(element);
        var declared = copy.Attributes().Where(a => a.IsNamespaceDeclaration).Select(a => a.Name).ToHashSet();
        foreach (var attribute in element.Ancestors().SelectMany(ancestor => ancestor.Attributes()).Where(a => a.IsNamespaceDeclaration))
        {
            if (declared.Add(attribute.Name))
            {
                copy.Add(new XAttribute(attribute.Name, attribute.Value));
            }
        }

        return Write(copy.WriteTo);
    }

    private static string Write(Action<XmlWriter> write)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            using (var writer = XmlWriter.Create(text, WriterSettings))
            {
                write(writer);
            }

            return text.ToString();
        }
        catch (Exception e) when (e is XmlException or ArgumentException or InvalidOperationException)
        {
            return $"{e.GetType().Name}: {e.Message}";
        }
    }
}
