// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class OpenEhrXmlWriterErrorTests
{
    private const string InvalidCharacter =
        "The text contains a character XML 1.0 cannot carry (a control character other than tab, line feed and carriage return, U+FFFE, U+FFFF or an unpaired surrogate)";

    public static TheoryData<string, object, string> CharactersXmlCannotCarry() => new()
    {
        { "C0 control in a string", new DvText { Value = "a\u0001b" }, "/dv_text/value" },
        { "NUL in a string", new DvText { Value = "\0" }, "/dv_text/value" },
        { "U+FFFE in a string", new DvText { Value = "\uFFFE" }, "/dv_text/value" },
        { "string ending in a high surrogate", new DvText { Value = "a\uD800" }, "/dv_text/value" },
        { "string starting with a low surrogate", new DvText { Value = "\uDC00b" }, "/dv_text/value" },
        { "Character", new TermMapping { Match = '\u0001' }, "/term_mapping/match" },
        { "hash key", new TranslationDetails { Author = new Dictionary<string, string> { ["ok"] = "x", ["\u0001"] = "y" } }, "/translation_details/author[1]/@id" },
        { "hash value", new TranslationDetails { Author = new Dictionary<string, string> { ["name"] = "\uFFFF" } }, "/translation_details/author[0]" },
        { "archetype_node_id", new Element { ArchetypeNodeId = "at\u0002" }, "/element/@archetype_node_id" },
        { "list element", new ResourceDescription { OtherContributors = ["ok", "\uDBFF"] }, "/resource_description/other_contributors[1]" },
        { "Any slot", new ResourceUsage { Reference = "\u001F" }, "/resource_usage/reference" },
    };

    [Theory]
    [MemberData(nameof(CharactersXmlCannotCarry))]
    public void GivenACharacterXmlCannotCarry_WhenSerialized_ThenTheErrorNamesThePathAndNeverTheValue(string caseName, object value, string path)
    {
        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Serialize(value), caseName);

        error.XmlPath.ShouldBe(path, caseName);
        error.Reason.ShouldBe(InvalidCharacter, caseName);
        error.Message.ShouldBe($"{InvalidCharacter} at {path}.", caseName);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void GivenANonFiniteReal_WhenSerialized_ThenTheErrorNamesThePath(double magnitude)
    {
        var element = new Element { Value = new DvQuantity { Magnitude = magnitude, Units = "1" } };

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Serialize(element));

        error.XmlPath.ShouldBe("/element/value/magnitude");
        error.Message.ShouldBe("A Real value is not finite, and canonical XML has no representation for it at /element/value/magnitude.");
    }

    [Fact]
    public void GivenNestingOf256Elements_WhenSerialized_ThenItIsWritten()
    {
        var xml = OpenEhrXml.Serialize(ClusterChain(256));

        // Clusters at depths 1 to 256: the root, 254 enclosing items elements, and the empty deepest one.
        xml.ShouldEndWith("<items xsi:type=\"CLUSTER\" />" + string.Concat(Enumerable.Repeat("</items>", 254)) + "</cluster>");
    }

    [Fact]
    public void GivenNestingOf257Elements_WhenSerialized_ThenTheErrorNamesTheElementBeyondTheLimit()
    {
        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Serialize(ClusterChain(257)));

        error.XmlPath.ShouldBe("/cluster" + string.Concat(Enumerable.Repeat("/items[0]", 256)));
        error.Reason.ShouldBe("The maximum depth of 256 elements is exceeded; the object graph is too deep or cyclic");
    }

    [Fact]
    public void GivenNestingOf256ElementsEndingInAPrimitive_WhenSerialized_ThenThePrimitiveElementCountsTowardTheLimit()
    {
        // 254 clusters, then name (255) and name/value (256): the limit is reached exactly, not exceeded.
        var deepest = ClusterChain(254);
        LastCluster(deepest).Name = new DvText { Value = "x" };
        var tooDeep = ClusterChain(255);
        LastCluster(tooDeep).Name = new DvText { Value = "x" };

        OpenEhrXml.Serialize(deepest).ShouldContain("<name><value>x</value></name>");
        Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Serialize(tooDeep)).XmlPath.ShouldEndWith("/items[0]/name/value");
    }

    [Fact]
    public void GivenACyclicGraph_WhenSerialized_ThenTheDepthLimitStopsIt()
    {
        var cluster = new Cluster();
        cluster.Items = [cluster];

        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Serialize(cluster));

        error.XmlPath.ShouldStartWith("/cluster/items[0]/items[0]/items[0]");
    }

    public static TheoryData<string, object, string> ValuesOutsideTheirLogicalSlot() => new()
    {
        { "Real where DV_TEMPORAL.accuracy is a DV_DURATION", new DvDateTime { Value = "2020", Accuracy = 5.0 }, "/dv_date_time/accuracy" },
        { "RM object where DV_AMOUNT.accuracy is a Real", new DvCount { Accuracy = new DvText { Value = "x" } }, "/dv_count/accuracy" },
        { "string where DV_AMOUNT.accuracy is a Real", new DvCount { Accuracy = "0.5" }, "/dv_count/accuracy" },
        { "octets in an Any slot", new ResourceUsage { Reference = new byte[] { 1 } }, "/resource_usage/reference" },
        {
            "DV_COUNT bound where DV_QUANTITY.normal_range is DV_INTERVAL<DV_QUANTITY>",
            new DvQuantity { Magnitude = 1, Units = "1", NormalRange = new DvInterval<DvOrdered> { Lower = new DvCount { Magnitude = 1 } } },
            "/dv_quantity/normal_range/lower"
        },
        { "DV_TEXT where GENERIC_CONTENT_ITEM.item is a LOCATABLE", new GenericContentItem { Item = new DvText { Value = "x" } }, "/generic_content_item/item" },
        { "enumeration in an RM-object slot", new DvDate { Value = "2020", Accuracy = ViewStatus.Active }, "/dv_date/accuracy" },
        { "unregistered CLR type", new DvCount { Accuracy = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc) }, "/dv_count/accuracy" },
        { "long no double represents in a Real slot", new DvCount { Accuracy = 9_007_199_254_740_993L }, "/dv_count/accuracy" },
        { "null list element", new Cluster { Items = [new Element(), null!] }, "/cluster/items[1]" },
        { "null hash value", new ResourceDescription { Details = new Dictionary<string, ResourceDescriptionItem> { ["en"] = null! } }, "/resource_description/details[0]" },
        {
            "two hash keys of the same text",
            new TranslationDetails { Author = new Dictionary<string, string>(new ReferenceStringComparer()) { ["k"] = "a", [new string('k', 1)] = "b" } },
            "/translation_details/author[1]/@id"
        },
    };

    [Theory]
    [MemberData(nameof(ValuesOutsideTheirLogicalSlot))]
    public void GivenAValueThatCannotBeWritten_WhenSerialized_ThenTheErrorNamesItsPathAndNoValue(string caseName, object value, string path)
    {
        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Serialize(value), caseName);

        error.XmlPath.ShouldBe(path, caseName);
        error.Message.ShouldBe($"{error.Reason} at {path}.", caseName);
        error.Message.ShouldNotContain("0.5", Case.Sensitive, caseName);
        error.Message.ShouldNotContain("9007199254740993", Case.Sensitive, caseName);
        error.Message.ShouldNotContain("2020", Case.Sensitive, caseName);
    }

    [Fact]
    public void GivenAnUnregisteredOrNullRoot_WhenSerialized_ThenArgumentExceptionsAreThrown()
    {
        Should.Throw<ArgumentException>(() => OpenEhrXml.Serialize("not an RM object"));
        Should.Throw<ArgumentNullException>(() => OpenEhrXml.Serialize(null!));
        Should.Throw<ArgumentNullException>(() => OpenEhrXml.SerializeToUtf8Bytes(null!));
    }

    [Fact]
    public void GivenAnUndefinedNamespaceProfile_WhenSerialized_ThenArgumentOutOfRangeExceptionIsThrown()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => OpenEhrXml.Serialize(new DvText { Value = "x" }, (OpenEhrXmlNamespace)2));
    }

    private static Cluster ClusterChain(int depth)
    {
        var root = new Cluster();
        var current = root;
        for (var level = 1; level < depth; level++)
        {
            var next = new Cluster();
            current.Items = [next];
            current = next;
        }

        return root;
    }

    private static Cluster LastCluster(Cluster root)
    {
        var current = root;
        while (current.Items is [Cluster next])
        {
            current = next;
        }

        return current;
    }

    private sealed class ReferenceStringComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => ReferenceEquals(x, y);

        public int GetHashCode(string obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
