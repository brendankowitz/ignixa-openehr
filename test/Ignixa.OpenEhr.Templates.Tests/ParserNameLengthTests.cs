// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// An object's <c>rm_type_name</c> and an attribute's <c>rm_attribute_name</c>, including a template default value's
/// <c>rm_attribute_name</c> and its <c>xsi:type</c> (the value's RM type name), are at most 256 characters as written,
/// surrounding whitespace included; a longer one is a syntax error at its node, with a fixed reason that never quotes
/// it, raised before the name is trimmed, copied or hashed.
/// </summary>
public class ParserNameLengthTests
{
    private const int MaxNameLength = 256;

    public static TheoryData<string, string> Names() => new()
    {
        { "rm_type_name", "unpadded" }, { "rm_type_name", "padded" },
        { "rm_attribute_name", "unpadded" }, { "rm_attribute_name", "padded" },
    };

    [Theory]
    [MemberData(nameof(Names))]
    public void GivenANameOfExactlyTheLimit_WhenParsing_ThenItIsReadTrimmed(string field, string form)
    {
        var name = Name(field, form, MaxNameLength);

        var template = Fixtures.ParseXml(Template(definitionContent: Content(field, name)));

        var attribute = template.Definition.Children.ShouldHaveSingleItem();
        if (field == "rm_type_name")
        {
            attribute.Children.ShouldHaveSingleItem().RmTypeName.ShouldBe(name.Trim());
        }
        else
        {
            attribute.RmAttributeName.ShouldBe(name.Trim());
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void GivenANameOneOverTheLimit_WhenParsing_ThenItIsASyntaxErrorAtItsElementThatDoesNotQuoteIt(string field, string form)
    {
        var name = Name(field, form, MaxNameLength + 1);
        var xml = Template(definitionContent: Content(field, name));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldBe($"'{field}' exceeds the maximum length of {MaxNameLength} characters");
        error.Message.ShouldNotContain("XXXX");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf($"<{field}>{name}<", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("rm_type_name")]
    [InlineData("rm_attribute_name")]
    public void GivenANameOfOneAndTwoMebicharsWithASurroundingSpace_WhenTheConstraintsAreRead_ThenTheRefusalCopiesNothingOfIt(string field)
    {
        // Trimming the surrounding space would copy the whole name; the length is checked first.
        var small = Loaded(Template(definitionContent: Content(field, new string('X', 1024 * 1024) + " ")));
        var large = Loaded(Template(definitionContent: Content(field, new string('X', 2 * 1024 * 1024) + " ")));
        Read(Loaded(Template(definitionContent: Content(field, "X "))));

        var allocatedSmall = Allocated(() => Read(small));
        var allocatedLarge = Allocated(() => Read(large));

        allocatedSmall.ShouldBeLessThan(64 * 1024);
        (allocatedLarge - allocatedSmall).ShouldBeLessThan(1024);
    }

    public static TheoryData<string, string> DefaultNames() => new()
    {
        { "rm_attribute_name", "unpadded" }, { "rm_attribute_name", "padded" },
        { "xsi:type", "unpadded" }, { "xsi:type", "padded" },
    };

    [Theory]
    [MemberData(nameof(DefaultNames))]
    public void GivenADefaultValueNameOfExactlyTheLimit_WhenParsing_ThenItIsKeptTrimmed(string field, string form)
    {
        var name = Name(field, form, MaxNameLength);

        var value = Fixtures.ParseXml(Template(afterDefinition: DefaultConstraint(field, name))).DefaultValues.ShouldHaveSingleItem();

        (field == "xsi:type" ? value.RmTypeName : value.RmAttributeName).ShouldBe(name.Trim());
    }

    [Theory]
    [MemberData(nameof(DefaultNames))]
    public void GivenADefaultValueNameOneOverTheLimit_WhenParsing_ThenItIsASyntaxErrorAtItsNodeThatDoesNotQuoteIt(string field, string form)
    {
        var name = Name(field, form, MaxNameLength + 1);
        var xml = Template(afterDefinition: DefaultConstraint(field, name));

        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldBe($"'{field}' exceeds the maximum length of {MaxNameLength} characters");
        error.Message.ShouldNotContain("XXXX");
        var at = field == "xsi:type"
            ? xml.IndexOf($"xsi:type=\"{name}\"", StringComparison.Ordinal) - 1 // an attribute's position is its first character, not after a '<'
            : xml.IndexOf($"<{field}>{name}<", StringComparison.Ordinal);
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, at));
    }

    /// <summary>A name of <paramref name="length"/> characters: <c>X</c>s, or a real name of its kind with surrounding spaces.</summary>
    private static string Name(string field, string form, int length)
    {
        var word = field switch
        {
            "rm_type_name" => "SECTION",
            "xsi:type" => "DV_TEXT",
            _ => "content",
        };
        return form == "unpadded" ? new string('X', length) : " " + word + new string(' ', length - word.Length - 1);
    }

    /// <summary>A template constraint holding one default value, with <paramref name="name"/> as its <paramref name="field"/>.</summary>
    private static string DefaultConstraint(string field, string name)
    {
        var (attribute, type) = field == "xsi:type" ? ("value", name) : (name, "DV_TEXT");
        return $"<constraints><attributes><rm_attribute_name>{attribute}</rm_attribute_name>" +
            $"<children><default_value xsi:type=\"{type}\"><value>text</value></default_value></children>" +
            "<differential_path>/content[at0001]</differential_path></attributes></constraints>";
    }

    /// <summary>The definition's content: an attribute holding one object, with <paramref name="name"/> as its <paramref name="field"/>.</summary>
    private static string Content(string field, string name) =>
        field == "rm_type_name" ? Attribute("content", ComplexObject(name, "at0001")) : Attribute(name, ComplexObject("SECTION", "at0001"));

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
