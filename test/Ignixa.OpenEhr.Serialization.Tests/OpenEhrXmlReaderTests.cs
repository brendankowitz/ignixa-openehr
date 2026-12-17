// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class OpenEhrXmlReaderTests
{
    private const string Namespaces = "xmlns=\"http://schemas.openehr.org/v2\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    public static TheoryData<string, object> WrittenValues() => new()
    {
        {
            "DV_QUANTITY with a normal range",
            new DvQuantity
            {
                Magnitude = 120,
                Units = "mm[Hg]",
                Precision = 0,
                NormalStatus = Code("openehr_normal_statuses", "N"),
                NormalRange = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 90, Units = "mm[Hg]" }, LowerIncluded = true, UpperUnbounded = true },
            }
        },
        {
            "ELEMENT",
            new Element
            {
                ArchetypeNodeId = "at0001",
                Name = new DvCodedText { Value = "Flag", DefiningCode = Code("local", "at0001") },
                Uid = new HierObjectId { Value = "8b4e0f4a-7e0c-4a6f-9c6e-0c1f1d2b3a4c" },
                Value = new DvBoolean { Value = true },
            }
        },
        {
            "hashes of strings and RM objects",
            new ResourceDescription
            {
                OriginalAuthor = new Dictionary<string, string> { ["name"] = "A. Author", ["email"] = "a@example.org" },
                LifecycleState = "published",
                Details = new Dictionary<string, ResourceDescriptionItem> { ["en"] = new() { Purpose = "Test", Keywords = ["a", "b"] } },
            }
        },
        {
            "GENERIC_CONTENT_ITEM",
            new GenericContentItem { ArchetypeNodeId = "at1", Name = new DvText { Value = "n" }, IsPrimary = true, OtherDetails = new Dictionary<string, string> { ["k"] = "v" } }
        },
        {
            "ORIGINAL_VERSION",
            new OriginalVersion<Composition>
            {
                Uid = new ObjectVersionId { Value = "8b4e0f4a-7e0c-4a6f-9c6e-0c1f1d2b3a4c::local::1" },
                Data = new Composition { ArchetypeNodeId = "openEHR-EHR-COMPOSITION.minimal.v1", Name = new DvText { Value = "c" } },
                LifecycleState = new DvCodedText { Value = "complete", DefiningCode = Code("openehr", "532") },
            }
        },
        { "DV_MULTIMEDIA", new DvMultimedia { Data = [0x00, 0xFF, 0x10], Size = 3, MediaType = Code("IANA_media-types", "text/plain") } },
        { "OBSERVATION", new Observation { Data = new History<ItemStructure> { Events = [new PointEvent<ItemStructure> { Data = new ItemTree { Items = [new Element { Value = new DvCount { Magnitude = 3, Accuracy = 0.5 } }] } }] } } },
        { "integer in an object-typed Real slot", new DvCount { Magnitude = 1, Accuracy = 2 } },
        { "enumeration root", ProportionKind.PkPercent },
    };

    [Theory]
    [MemberData(nameof(WrittenValues))]
    public void GivenWriterOutputInEitherNamespace_WhenRead_ThenItWritesBackIdenticallyAndAsTheSameJson(string caseName, object value)
    {
        var rmTypeName = RmName(value);
        foreach (var ns in new[] { OpenEhrXmlNamespace.V2, OpenEhrXmlNamespace.V1 })
        {
            var xml = OpenEhrXml.Serialize(value, ns);

            var read = OpenEhrXml.Deserialize(xml, rmTypeName);

            OpenEhrXml.Serialize(read, ns).ShouldBe(xml, caseName);
            OpenEhrJson.Serialize(read).ShouldBe(OpenEhrJson.Serialize(value), caseName);
        }
    }

    public static TheoryData<object, Type> AnySlotPrimitives() => new()
    {
        { "text", typeof(string) },
        { true, typeof(bool) },
        { 42, typeof(int) },
        { 3_000_000_000L, typeof(long) },
        { 0.5d, typeof(double) },
        { 1d, typeof(double) },
        { -0d, typeof(double) },
    };

    [Theory]
    [MemberData(nameof(AnySlotPrimitives))]
    public void GivenAPrimitiveInAnAnySlot_WhenRoundTripped_ThenItsXsdTypeRestoresTheClrType(object reference, Type expectedType)
    {
        var xml = OpenEhrXml.Serialize(new ResourceUsage { Reference = reference });

        var read = OpenEhrXml.Deserialize<ResourceUsage>(xml).Reference;

        read.ShouldBe(reference);
        read!.GetType().ShouldBe(expectedType);
    }

    [Fact]
    public void GivenACharacterOrEnumerationInAnAnySlot_WhenRoundTripped_ThenItReadsBackAsTheJsonReaderWouldReadIt()
    {
        OpenEhrXml.Deserialize<ResourceUsage>(OpenEhrXml.Serialize(new ResourceUsage { Reference = 'c' })).Reference.ShouldBe("c");
        OpenEhrXml.Deserialize<ResourceUsage>(OpenEhrXml.Serialize(new ResourceUsage { Reference = ProportionKind.PkPercent })).Reference.ShouldBe(2);
        OpenEhrXml.Deserialize<ResourceUsage>(OpenEhrXml.Serialize(new ResourceUsage { Reference = ViewStatus.Inactive })).Reference.ShouldBe("inactive");
    }

    [Theory]
    [InlineData("a\r\nb\rc\n")]
    [InlineData(" \t\n ")]
    [InlineData("\r")]
    [InlineData("")]
    [InlineData("  padded  ")]
    public void GivenLineEndsAndWhitespace_WhenRoundTripped_ThenTheStringIsUnchanged(string value)
    {
        var text = OpenEhrXml.Deserialize<DvText>(OpenEhrXml.Serialize(new DvText { Value = value }));
        var element = OpenEhrXml.Deserialize<Element>(OpenEhrXml.Serialize(new Element { ArchetypeNodeId = value }));
        var details = OpenEhrXml.Deserialize<TranslationDetails>(OpenEhrXml.Serialize(new TranslationDetails { Author = new Dictionary<string, string> { [value] = value } }));

        text.Value.ShouldBe(value);
        element.ArchetypeNodeId.ShouldBe(value);
        details.Author.ShouldNotBeNull().ShouldContainKeyAndValue(value, value);
    }

    [Fact]
    public void GivenAbsentMandatoryAndOptionalContainers_WhenRead_ThenMandatoryOnesAreEmptyAndOptionalOnesNull()
    {
        var cluster = OpenEhrXml.Deserialize<Cluster>($"<cluster {Namespaces} archetype_node_id=\"at1\"/>");
        var description = OpenEhrXml.Deserialize<ResourceDescription>($"<resource_description {Namespaces}/>");
        var text = OpenEhrXml.Deserialize<DvText>($"<dv_text {Namespaces}><value>x</value></dv_text>");

        cluster.Items.ShouldNotBeNull().ShouldBeEmpty();
        description.OriginalAuthor.ShouldNotBeNull().ShouldBeEmpty();
        description.Details.ShouldNotBeNull().ShouldBeEmpty();
        description.OtherDetails.ShouldBeNull();
        text.Mappings.ShouldBeNull();
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData(" false\n", false)]
    [InlineData("0", false)]
    public void GivenAnXsdBooleanLexicalForm_WhenRead_ThenItIsAccepted(string text, bool expected)
    {
        var value = OpenEhrXml.Deserialize<DvBoolean>($"<dv_boolean {Namespaces}><value>{text}</value></dv_boolean>");

        value.Value.ShouldBe(expected);
    }

    [Fact]
    public void GivenBase64WithWhitespace_WhenRead_ThenTheWhitespaceIsIgnored()
    {
        var multimedia = OpenEhrXml.Deserialize<DvMultimedia>($"<dv_multimedia {Namespaces}><data>\n  AP\r\n8Q  \t</data><size>3</size></dv_multimedia>");

        multimedia.Data.ShouldBe(new byte[] { 0x00, 0xFF, 0x10 });
    }

    [Fact]
    public void GivenContainerElementsInterleavedWithOthers_WhenRead_ThenTheyAreAppendedInDocumentOrder()
    {
        var xml = $"<cluster {Namespaces} archetype_node_id=\"at1\">"
            + "<items xsi:type=\"ELEMENT\" archetype_node_id=\"at2\"/><name><value>n</value></name><items xsi:type=\"CLUSTER\" archetype_node_id=\"at3\"/></cluster>";

        var cluster = OpenEhrXml.Deserialize<Cluster>(xml);

        cluster.Items.ShouldNotBeNull().Select(i => i.ArchetypeNodeId).ShouldBe(["at2", "at3"]);
        cluster.Name.ShouldNotBeNull().Value.ShouldBe("n");
    }

    [Fact]
    public void GivenAnElementWithoutXsiTypeWhoseXsdTypeIsAConcreteTypeTheSlotAccepts_WhenRead_ThenItHasThatType()
    {
        // OBSERVATION.data is declared HISTORY by the XSD; ITEM_SINGLE.item ELEMENT.
        var observation = OpenEhrXml.Deserialize<Observation>($"<observation {Namespaces} archetype_node_id=\"at1\"><data archetype_node_id=\"at2\"/></observation>");
        var single = OpenEhrXml.Deserialize<ItemSingle>($"<items {Namespaces} xsi:type=\"ITEM_SINGLE\" archetype_node_id=\"at1\"><item archetype_node_id=\"at2\"/></items>");

        observation.Data.ShouldBeOfType<History<ItemStructure>>();
        single.Item.ShouldBeOfType<Element>();
    }

    [Fact]
    public void GivenAnElementWithoutXsiTypeWhoseXsdTypeIsAbstract_WhenRead_ThenTheRmDeclaredTypeIsUsed()
    {
        // The XSD declares DV_INTERVAL.lower as DV_ORDERED (abstract); the RM declares DV_QUANTITY for DV_QUANTITY.normal_range.
        var xml = $"<dv_quantity {Namespaces}><normal_range><lower><magnitude>1</magnitude><units>1</units></lower>"
            + "<lower_included>true</lower_included><upper_included>false</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>true</upper_unbounded>"
            + "</normal_range><magnitude>2</magnitude><units>1</units></dv_quantity>";

        var quantity = OpenEhrXml.Deserialize<DvQuantity>(xml);

        quantity.NormalRange.ShouldNotBeNull().Lower.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(1);
    }

    [Fact]
    public void GivenAnElementWithoutXsiTypeWhoseConcreteXsdTypeTheSlotRejects_WhenRead_ThenTheRmDeclaredTypeIsUsed()
    {
        // The XSD declares EXTRACT.participations as PARTICIPATION, which an RM EXTRACT_PARTICIPATION slot does not accept.
        var xml = $"<extract {Namespaces} archetype_node_id=\"at1\"><participations><performer>p</performer></participations><sequence_nr>1</sequence_nr></extract>";

        var extract = OpenEhrXml.Deserialize<Extract>(xml);

        extract.Participations.ShouldNotBeNull().ShouldHaveSingleItem().Performer.ShouldBe("p");
    }

    [Fact]
    public void GivenAnElementWithoutXsiTypeWhoseXsdAndRmTypesAreAbstract_WhenRead_ThenTheErrorRequiresXsiType()
    {
        var error = Should.Throw<OpenEhrXmlException>(() =>
            OpenEhrXml.Deserialize<Element>($"<element {Namespaces} archetype_node_id=\"at1\"><value><value>true</value></value></element>"));

        error.Reason.ShouldBe("xsi:type is required for the abstract type DATA_VALUE");
        error.XmlPath.ShouldBe("/element/value");
    }

    [Fact]
    public void GivenEveryLogicalAndStorageSlot_WhenTheReadersDefaultBranchesAreResolved_ThenTheyAgreeWhereverTheXsdBranchApplies()
    {
        // Runs the reader's own default branches over every (logical, storage) owner pair it can produce, widened generic
        // closures included, and compares logical and storage closures. They agree everywhere, so read(write(x)) does not depend
        // on which branch is taken; the counts show the comparison ran, the planted cases below that it would report a difference.
        var compared = 0;
        var widened = 0;
        var differing = new List<string>();
        foreach (var (logical, storage) in OwnerPairs())
        {
            foreach (var member in RmXmlObjectLayout.For(storage).Members)
            {
                if (member.Xsd?.XsdTypeName is not { } xsd || logical.FindAttribute(member.Attribute.Name) is not { } logicalAttribute)
                {
                    continue;
                }

                var slot = RmObjectSlot.ForAttribute(logicalAttribute, member.Attribute);
                if (RmXmlReader.TryResolveXsdDefault(slot, xsd, out var fromXsd))
                {
                    compared++;
                    widened += ReferenceEquals(logical, storage) ? 0 : 1;
                    if (DefaultDifference(fromXsd, RmXmlReader.TryResolveRmDefault(slot, out var fromRm) ? fromRm : null) is { } difference)
                    {
                        differing.Add($"{logical.RmName} stored as {storage.RmName}, {member.Attribute.Name}: {difference}");
                    }
                }
            }
        }

        compared.ShouldBeGreaterThan(500);
        widened.ShouldBeGreaterThan(0);
        differing.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPlantedXsdTypes_WhenTheReadersDefaultBranchesAreCompared_ThenLogicalStorageAndErrorDifferencesAreReported()
    {
        var element = RmTypeRegistry.Get("ELEMENT");
        var name = Slot(element, element, "name");
        var value = Slot(element, element, "value");
        var range = Slot(RmTypeRegistry.Get("REFERENCE_RANGE<DV_QUANTITY>"), RmTypeRegistry.Get("REFERENCE_RANGE<DV_ORDERED>"), "range");
        var quantity = RmTypeRegistry.Get("DV_INTERVAL<DV_QUANTITY>");
        var ordered = RmTypeRegistry.Get("DV_INTERVAL<DV_ORDERED>");

        // A different logical type, and a type where the RM default is an error.
        CompareDefaults(name, "DV_CODED_TEXT").ShouldBe("XSD DV_CODED_TEXT stored as DV_CODED_TEXT, RM DV_TEXT stored as DV_TEXT");
        CompareDefaults(name, "DV_TEXT").ShouldBeNull();
        CompareDefaults(value, "DV_BOOLEAN").ShouldBe("XSD DV_BOOLEAN stored as DV_BOOLEAN, RM (error)");

        // A widened generic: both branches give DV_INTERVAL<DV_QUANTITY> stored as DV_INTERVAL<DV_ORDERED>.
        RmXmlReader.TryResolveXsdDefault(range, "DV_INTERVAL", out var widened).ShouldBeTrue();
        (widened.Logical, widened.Storage).ShouldBe((quantity, ordered));
        CompareDefaults(range, "DV_INTERVAL").ShouldBeNull();

        // The comparison sees a storage-only difference too.
        DefaultDifference((quantity, ordered), (quantity, quantity)).ShouldBe(
            "XSD DV_INTERVAL<DV_QUANTITY> stored as DV_INTERVAL<DV_ORDERED>, RM DV_INTERVAL<DV_QUANTITY> stored as DV_INTERVAL<DV_QUANTITY>");
    }

    [Fact]
    public void GivenAnElementWithBothValueAndNullFlavour_WhenReadAndValidated_ThenNeitherTheReaderNorRmValidatorRejectsIt()
    {
        // Pins the README's statement that the XSD choice (and the matching RM invariant) is checked by neither.
        var xml = $"<element {Namespaces} archetype_node_id=\"at0001\"><name><value>n</value></name>"
            + "<value xsi:type=\"DV_BOOLEAN\"><value>true</value></value>"
            + "<null_flavour><value>unknown</value><defining_code><terminology_id><value>openehr</value></terminology_id><code_string>253</code_string></defining_code></null_flavour>"
            + "</element>";

        var element = OpenEhrXml.Deserialize<Element>(xml);

        element.Value.ShouldNotBeNull();
        element.NullFlavour.ShouldNotBeNull();
        RmValidator.Validate(element).ShouldBeEmpty();
    }

    [Fact]
    public void GivenADocumentInTheV1Namespace_WhenRead_ThenItIsAccepted()
    {
        var text = OpenEhrXml.Deserialize<DvText>("<dv_text xmlns=\"http://schemas.openehr.org/v1\"><value>x</value></dv_text>");

        text.Value.ShouldBe("x");
    }

    [Fact]
    public void GivenPrefixedOpenEhrElementsAndAPrefixedXsiType_WhenRead_ThenTheyResolveThroughTheirNamespaces()
    {
        var xml = "<oe:element xmlns:oe=\"http://schemas.openehr.org/v2\" xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\" archetype_node_id=\"at1\">"
            + "<oe:name i:type=\"oe:DV_CODED_TEXT\"><oe:value>n</oe:value><oe:defining_code><oe:terminology_id><oe:value>local</oe:value></oe:terminology_id>"
            + "<oe:code_string>at1</oe:code_string></oe:defining_code></oe:name></oe:element>";

        var element = OpenEhrXml.Deserialize<Element>(xml);

        element.Name.ShouldBeOfType<DvCodedText>().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("at1");
    }

    [Fact]
    public void GivenARootXsiTypeAndAStaticType_WhenRead_ThenTheRootMustConformAndAbstractStaticTypesNeedIt()
    {
        var tree = OpenEhrXml.Deserialize<ItemStructure>($"<items {Namespaces} xsi:type=\"ITEM_TREE\" archetype_node_id=\"at1\"/>");
        var notConforming = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize<Composition>($"<composition {Namespaces} xsi:type=\"EHR_STATUS\"/>"));
        var abstractRoot = Should.Throw<OpenEhrXmlException>(() => OpenEhrXml.Deserialize($"<items {Namespaces} archetype_node_id=\"at1\"/>", "ITEM_STRUCTURE"));

        tree.ShouldBeOfType<ItemTree>();
        notConforming.Reason.ShouldBe("RM type EHR_STATUS does not conform to COMPOSITION");
        notConforming.XmlPath.ShouldBe("/composition");
        abstractRoot.Reason.ShouldBe("xsi:type is required for the abstract type ITEM_STRUCTURE");
        abstractRoot.XmlPath.ShouldBe("/items");
    }

    [Fact]
    public void GivenStreamInput_WhenRead_ThenItReadsAsTheStringDoes()
    {
        var xml = OpenEhrXml.SerializeToUtf8Bytes(new DvText { Value = "é" });

        using var stream = new MemoryStream(xml);
        using var second = new MemoryStream(xml);

        OpenEhrXml.Deserialize<DvText>(stream).Value.ShouldBe("é");
        OpenEhrXml.Deserialize(second, "DV_TEXT").ShouldBeOfType<DvText>().Value.ShouldBe("é");
        stream.CanRead.ShouldBeTrue("the caller's stream is not disposed");
    }

    [Fact]
    public void GivenTheDefaultOptions_WhenInspected_ThenTheBudgetsAre50MiBAndAMillionElements()
    {
        OpenEhrXmlReaderOptions.Default.MaxDocumentSize.ShouldBe(52_428_800);
        OpenEhrXmlReaderOptions.Default.MaxElements.ShouldBe(1_000_000);
    }

    [Fact]
    public void GivenInvalidArguments_WhenRead_ThenArgumentExceptionsAreThrown()
    {
        Should.Throw<ArgumentNullException>(() => OpenEhrXml.Deserialize<DvText>((string)null!));
        Should.Throw<ArgumentNullException>(() => OpenEhrXml.Deserialize<DvText>((Stream)null!));
        Should.Throw<ArgumentNullException>(() => OpenEhrXml.Deserialize("<x/>", null!));
        Should.Throw<ArgumentException>(() => OpenEhrXml.Deserialize<string>("<x/>"));
        Should.Throw<ArgumentException>(() => OpenEhrXml.Deserialize("<x/>", "NOT_A_TYPE"));
        Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrXmlReaderOptions { MaxDocumentSize = 0 });
        Should.Throw<ArgumentOutOfRangeException>(() => new OpenEhrXmlReaderOptions { MaxElements = -1 });
    }

    public static TheoryData<string, string, string, string> InvalidDocuments() => new()
    {
        { "unknown element", $"<dv_text {Namespaces}><value>x</value><bogus_element/></dv_text>", "Unknown element for RM type DV_TEXT", "/dv_text" },
        { "XSD-only element", $"<dv_parsable {Namespaces}><value>x</value><formalism>f</formalism><size>1</size></dv_parsable>", "Unknown element for RM type DV_PARSABLE", "/dv_parsable" },
        { "element in another namespace", $"<dv_text {Namespaces}><value xmlns=\"urn:other\">x</value></dv_text>", "An element is not in the document's openEHR namespace", "/dv_text" },
        { "V1 element in a V2 document", $"<dv_text {Namespaces}><value xmlns=\"http://schemas.openehr.org/v1\">x</value></dv_text>", "An element is not in the document's openEHR namespace", "/dv_text" },
        { "root in another namespace", "<dv_text xmlns=\"urn:other\"><value>x</value></dv_text>", "The root element is not in an openEHR namespace (http://schemas.openehr.org/v2 or http://schemas.openehr.org/v1)", "/dv_text" },
        { "unknown attribute", $"<dv_text {Namespaces} bogus_attribute=\"1\"><value>x</value></dv_text>", "An XML attribute is not allowed on an element of RM type DV_TEXT", "/dv_text" },
        { "archetype_node_id on a non-LOCATABLE", $"<dv_text {Namespaces} archetype_node_id=\"at1\"><value>x</value></dv_text>", "An XML attribute is not allowed on an element of RM type DV_TEXT", "/dv_text" },
        { "schemaLocation below the root", $"<element {Namespaces} archetype_node_id=\"at1\"><name xsi:schemaLocation=\"a b\"><value>x</value></name></element>", "An XML attribute is not allowed on an element of RM type DV_TEXT", "/element/name" },
        { "attribute on a primitive", $"<dv_text {Namespaces}><value bogus=\"1\">x</value></dv_text>", "An XML attribute is not allowed on a primitive value element", "/dv_text/value" },
        { "xsi:type on a typed primitive", $"<dv_text {Namespaces}><value xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" xsi:type=\"xs:string\">x</value></dv_text>", "An XML attribute is not allowed on a primitive value element", "/dv_text/value" },
        { "repeated single-valued attribute", $"<dv_text {Namespaces}><value>x</value><value>y</value></dv_text>", "The element of the single-valued attribute 'value' is repeated", "/dv_text/value" },
        { "text in an RM object", $"<dv_text {Namespaces}>stray<value>x</value></dv_text>", "Text content is not allowed in an element of RM type DV_TEXT", "/dv_text" },
        { "CDATA in an RM object", $"<dv_text {Namespaces}><![CDATA[stray]]><value>x</value></dv_text>", "Text content is not allowed in an element of RM type DV_TEXT", "/dv_text" },
        { "element in a primitive", $"<dv_text {Namespaces}><value><b>x</b></value></dv_text>", "Element content is not allowed in a primitive value", "/dv_text/value" },
        { "xsi:nil on an object", $"<element {Namespaces} archetype_node_id=\"at1\"><name xsi:nil=\"true\"/></element>", "xsi:nil is not allowed", "/element/name" },
        { "xsi:nil on a primitive", $"<dv_text {Namespaces}><value xsi:nil=\"true\"/></dv_text>", "xsi:nil is not allowed", "/dv_text/value" },
        { "Boolean", $"<dv_boolean {Namespaces}><value>TRUE</value></dv_boolean>", "The text is not a Boolean (true, false, 1 or 0)", "/dv_boolean/value" },
        { "Integer out of range", $"<dv_ordinal {Namespaces}><value>2147483648</value></dv_ordinal>", "The text is not an Integer (a 32-bit integer)", "/dv_ordinal/value" },
        { "Integer with a fraction", $"<dv_ordinal {Namespaces}><value>1.0</value></dv_ordinal>", "The text is not an Integer (a 32-bit integer)", "/dv_ordinal/value" },
        { "Integer64 out of range", $"<dv_count {Namespaces}><magnitude>9223372036854775808</magnitude></dv_count>", "The text is not an Integer64 (a 64-bit integer)", "/dv_count/magnitude" },
        { "Real INF", $"<dv_quantity {Namespaces}><magnitude>INF</magnitude></dv_quantity>", "The text is not a finite Real", "/dv_quantity/magnitude" },
        { "Real NaN", $"<dv_quantity {Namespaces}><magnitude>NaN</magnitude></dv_quantity>", "The text is not a finite Real", "/dv_quantity/magnitude" },
        { "Real Infinity", $"<dv_quantity {Namespaces}><magnitude>-Infinity</magnitude></dv_quantity>", "The text is not a finite Real", "/dv_quantity/magnitude" },
        { "Real overflowing", $"<dv_quantity {Namespaces}><magnitude>1e999</magnitude></dv_quantity>", "The text is not a finite Real", "/dv_quantity/magnitude" },
        { "Character of two characters", $"<term_mapping {Namespaces}><match>==</match></term_mapping>", "The text is not a single Character", "/term_mapping/match" },
        { "invalid base64", $"<dv_multimedia {Namespaces}><data>!!!!</data><size>1</size></dv_multimedia>", "The text is not base64 for an Array<Octet>", "/dv_multimedia/data" },
        { "unknown enumeration value", $"<view_status {Namespaces}>retired</view_status>", "The text is not a value of the RM enumeration VIEW_STATUS", "/view_status" },
        { "missing non-nullable value", $"<dv_quantity {Namespaces}><units>1</units></dv_quantity>", "The mandatory attribute 'magnitude' of RM type DV_QUANTITY is missing, and its value type cannot represent absence", "/dv_quantity/magnitude" },
        { "Any slot without xsi:type", $"<resource_usage {Namespaces}><reference>x</reference></resource_usage>", "xsi:type is required in an Any slot", "/resource_usage/reference" },
        { "unsupported XSD type in an Any slot", $"<resource_usage {Namespaces}><reference xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" xsi:type=\"xs:decimal\">1</reference></resource_usage>", "The xsi:type names an XML Schema type that is not read in an Any slot", "/resource_usage/reference" },
        { "XSD type in an RM slot", $"<element {Namespaces} archetype_node_id=\"at1\"><value xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" xsi:type=\"xs:string\">x</value></element>", "An XML Schema type in xsi:type is allowed only for a primitive in an Any slot", "/element/value" },
        { "unregistered xsi:type", $"<element {Namespaces} archetype_node_id=\"at1\"><value xsi:type=\"SECRET_TYPE\"/></element>", "The xsi:type names no registered RM type", "/element/value" },
        { "xsi:type that is not a QName", $"<element {Namespaces} archetype_node_id=\"at1\"><value xsi:type=\"DV_INTERVAL&lt;DV_QUANTITY&gt;\"/></element>", "The xsi:type value is not a QName", "/element/value" },
        { "undeclared xsi:type prefix", $"<element {Namespaces} archetype_node_id=\"at1\"><value xsi:type=\"zz:DV_BOOLEAN\"/></element>", "The xsi:type prefix is not declared", "/element/value" },
        { "xsi:type in a foreign namespace", $"<element {Namespaces} archetype_node_id=\"at1\"><value xmlns:f=\"urn:f\" xsi:type=\"f:DV_BOOLEAN\"/></element>", "The xsi:type is in neither the document's openEHR namespace nor the XML Schema namespace", "/element/value" },
        { "non-conforming xsi:type", $"<element {Namespaces} archetype_node_id=\"at1\"><name xsi:type=\"DV_BOOLEAN\"/></element>", "RM type DV_BOOLEAN does not conform to DV_TEXT", "/element/name" },
        { "abstract xsi:type", $"<element {Namespaces} archetype_node_id=\"at1\"><value xsi:type=\"DV_ORDERED\"/></element>", "RM type DV_ORDERED is abstract or an enumeration and cannot be read as an object", "/element/value" },
        { "Hash entry without id", $"<translation_details {Namespaces}><author>x</author></translation_details>", "A Hash entry has no id attribute", "/translation_details/author[0]" },
        { "duplicate Hash id", $"<translation_details {Namespaces}><author id=\"k\">x</author><author id=\"k\">y</author></translation_details>", "Two Hash entries have the same id", "/translation_details/author[1]/@id" },
        { "id outside a Hash", $"<dv_text {Namespaces}><value id=\"k\">x</value></dv_text>", "An XML attribute is not allowed on a primitive value element", "/dv_text/value" },
    };

    [Theory]
    [MemberData(nameof(InvalidDocuments))]
    public void GivenAnInvalidDocument_WhenRead_ThenTheFixedReasonPathAndLineAreReported(string caseName, string xml, string reason, string path)
    {
        var rmTypeName = caseName == "unknown enumeration value" ? "VIEW_STATUS" : null;

        var error = Should.Throw<OpenEhrXmlException>(() => rmTypeName is null ? OpenEhrXml.Deserialize(xml, RootType(xml)) : OpenEhrXml.Deserialize(xml, rmTypeName), caseName);

        error.Reason.ShouldBe(reason, caseName);
        error.XmlPath.ShouldBe(path, caseName);
        error.LineNumber.ShouldBe(1, caseName);
        error.LinePosition.ShouldBeGreaterThan(0, caseName);
        error.Message.ShouldBe($"{reason} at {path}. Line 1, position {error.LinePosition}.", caseName);
        error.InnerException.ShouldBeNull(caseName);
    }

    [Fact]
    public void GivenTheV1Namespace_WhenRoundTrippedThroughStreams_ThenTheBytesAreUnchanged()
    {
        var bytes = OpenEhrXml.SerializeToUtf8Bytes(new DvText { Value = "x" }, OpenEhrXmlNamespace.V1);
        using var stream = new MemoryStream(bytes);

        var read = OpenEhrXml.Deserialize<DvText>(stream);

        OpenEhrXml.SerializeToUtf8Bytes(read, OpenEhrXmlNamespace.V1).ShouldBe(bytes);
        Encoding.UTF8.GetString(bytes).ShouldContain("http://schemas.openehr.org/v1");
    }

    /// <summary>How the reader's two default branches differ for a slot and a (planted) XSD type; null when they agree or the XSD branch does not apply.</summary>
    private static string? CompareDefaults(RmObjectSlot slot, string xsdTypeName) =>
        RmXmlReader.TryResolveXsdDefault(slot, xsdTypeName, out var fromXsd)
            ? DefaultDifference(fromXsd, RmXmlReader.TryResolveRmDefault(slot, out var fromRm) ? fromRm : null)
            : null;

    /// <summary>The difference between the XSD branch's closures and the RM branch's (null when the RM branch is an error).</summary>
    private static string? DefaultDifference((RmTypeInfo Logical, RmTypeInfo Storage) fromXsd, (RmTypeInfo Logical, RmTypeInfo Storage)? fromRm) =>
        fromRm is { } rm && ReferenceEquals(rm.Logical, fromXsd.Logical) && ReferenceEquals(rm.Storage, fromXsd.Storage)
            ? null
            : $"XSD {fromXsd.Logical.RmName} stored as {fromXsd.Storage.RmName}, RM {(fromRm is { } other ? $"{other.Logical.RmName} stored as {other.Storage.RmName}" : "(error)")}";

    private static RmObjectSlot Slot(RmTypeInfo logical, RmTypeInfo storage, string attribute) =>
        RmObjectSlot.ForAttribute(logical.FindAttribute(attribute)!, storage.FindAttribute(attribute)!);

    /// <summary>
    /// Every (logical, storage) owner pair the reader can read attributes through: each concrete registered type as itself, then,
    /// to a fixed point, every pair an attribute slot of a known pair resolves a generic name or closure to.
    /// </summary>
    private static HashSet<(RmTypeInfo Logical, RmTypeInfo Storage)> OwnerPairs()
    {
        var concrete = RmTypeRegistry.All.Where(t => !t.IsEnumeration && !t.IsAbstract).ToList();
        var names = concrete.Where(t => t.RmName.Contains('<', StringComparison.Ordinal))
            .SelectMany(t => new[] { t.RmName, t.RmGenericName })
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var pairs = concrete.Select(t => (t, t)).ToHashSet();
        var pending = new Queue<(RmTypeInfo Logical, RmTypeInfo Storage)>(pairs);
        while (pending.TryDequeue(out var owner))
        {
            foreach (var storageAttribute in owner.Storage.Attributes)
            {
                if (owner.Logical.FindAttribute(storageAttribute.Name) is not { } logicalAttribute)
                {
                    continue;
                }

                var slot = RmObjectSlot.ForAttribute(logicalAttribute, storageAttribute);
                foreach (var name in names)
                {
                    if (slot.TryResolve(name, out var resolution) && !resolution.Storage.IsAbstract && pairs.Add(resolution))
                    {
                        pending.Enqueue(resolution);
                    }
                }
            }
        }

        return pairs;
    }

    private static CodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    private static string RmName(object value) =>
        RmTypeRegistry.TryGetByClrType(value.GetType(), out var info) ? info.RmName : throw new ArgumentException("not an RM type", nameof(value));

    /// <summary>The RM type a test document's root element stands for, by the writer's root naming rule.</summary>
    private static string RootType(string xml)
    {
        var start = xml.IndexOf('<', StringComparison.Ordinal) + 1;
        var name = xml[start..xml.IndexOfAny([' ', '>', '/'], start)];
        return name.Contains(':', StringComparison.Ordinal) ? name[(name.IndexOf(':', StringComparison.Ordinal) + 1)..].ToUpperInvariant() : name.ToUpperInvariant();
    }
}
