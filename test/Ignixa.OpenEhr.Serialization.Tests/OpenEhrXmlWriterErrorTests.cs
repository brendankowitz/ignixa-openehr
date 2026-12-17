// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    private const string DuplicateHashKey = "dup-key-4f7e";

    public static TheoryData<string, object, string, string, string> ValuesOutsideTheirLogicalSlot() => new()
    {
        {
            "Real where DV_TEMPORAL.accuracy is a DV_DURATION", new DvDateTime { Value = "2020", Accuracy = 5.25 }, "/dv_date_time/accuracy",
            "A Double value does not conform to DV_DURATION, the declared type of 'accuracy'", "5.25"
        },
        {
            "RM object where DV_AMOUNT.accuracy is a Real", new DvCount { Accuracy = new DvText { Value = "text-6b1d" } }, "/dv_count/accuracy",
            "RM type DV_TEXT does not conform to Real, the declared type of 'accuracy'", "text-6b1d"
        },
        {
            "string where DV_AMOUNT.accuracy is a Real", new DvCount { Accuracy = "0.5" }, "/dv_count/accuracy",
            "A String value does not conform to Real, the declared type of 'accuracy'", "0.5"
        },
        {
            "octets in an Any slot", new ResourceUsage { Reference = new byte[] { 0x41, 0x42 } }, "/resource_usage/reference",
            "A Byte[] value does not conform to Any, the declared type of 'reference'", "QUI="
        },
        {
            "DV_COUNT bound where DV_QUANTITY.normal_range is DV_INTERVAL<DV_QUANTITY>",
            new DvQuantity { Magnitude = 1, Units = "1", NormalRange = new DvInterval<DvOrdered> { Lower = new DvCount { Magnitude = 4711 } } },
            "/dv_quantity/normal_range/lower",
            "RM type DV_COUNT does not conform to DV_QUANTITY, the declared type of 'lower'", "4711"
        },
        {
            "DV_TEXT where GENERIC_CONTENT_ITEM.item is a LOCATABLE", new GenericContentItem { Item = new DvText { Value = "text-9c2e" } }, "/generic_content_item/item",
            "RM type DV_TEXT does not conform to LOCATABLE, the declared type of 'item'", "text-9c2e"
        },
        {
            "enumeration in an RM-object slot", new DvDate { Value = "2020", Accuracy = ViewStatus.Active }, "/dv_date/accuracy",
            "The VIEW_STATUS value does not conform to DV_DURATION, the declared type of 'accuracy'", "active"
        },
        {
            "unregistered CLR type", new DvCount { Accuracy = new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc) }, "/dv_count/accuracy",
            "A value of CLR type System.DateTime is neither an RM primitive nor a registered RM type", "2031"
        },
        {
            "long no double represents in a Real slot", new DvCount { Accuracy = 9_007_199_254_740_993L }, "/dv_count/accuracy",
            "An Integer64 value has no exact Real representation for Real 'accuracy'", "9007199254740993"
        },
        {
            "null list element", new Cluster { Items = [new Element { ArchetypeNodeId = "at-3e8a" }, null!] }, "/cluster/items[1]",
            "A null container element has no canonical XML representation", "at-3e8a"
        },
        {
            "null hash value", new ResourceDescription { Details = new Dictionary<string, ResourceDescriptionItem> { ["key-5a0c"] = null! } }, "/resource_description/details[0]",
            "A null container element has no canonical XML representation", "key-5a0c"
        },
        {
            // A reference-equality comparer keeps two keys of the same text apart in the dictionary.
            "two hash keys of the same text",
            new TranslationDetails
            {
                Author = new Dictionary<string, string>(ReferenceEqualityComparer.Instance)
                {
                    [DuplicateHashKey] = "a",
                    [new string(DuplicateHashKey.ToCharArray())] = "b",
                },
            },
            "/translation_details/author[1]/@id",
            "Two hash keys have the same text, so their entries could not be told apart", DuplicateHashKey
        },
    };

    [Theory]
    [MemberData(nameof(ValuesOutsideTheirLogicalSlot))]
    public void GivenAValueThatCannotBeWritten_WhenSerialized_ThenTheErrorHasItsFixedReasonAndPathAndNoValue(string caseName, object value, string path, string reason, string valueText)
    {
        var error = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Serialize(value), caseName);

        error.Reason.ShouldBe(reason, caseName);
        error.XmlPath.ShouldBe(path, caseName);
        error.Message.ShouldBe($"{reason} at {path}.", caseName);
        error.Message.ShouldNotContain(valueText, Case.Insensitive, caseName);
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
}
