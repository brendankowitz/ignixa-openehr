// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Xml.Linq;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class OpenEhrXmlWriterTests
{
    private const string Declaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>";
    private const string Namespaces = "xmlns=\"http://schemas.openehr.org/v2\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";
    private const string XsDeclaration = "xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"";

    private static readonly XNamespace V2 = OpenEhrXml.V2NamespaceUri;
    private static readonly XName XsiType = XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance") + "type";

    [Fact]
    public void GivenADvQuantity_WhenSerialized_ThenElementsFollowTheXsdSequenceNotRmOrder()
    {
        // RM order is normal_status first and precision before units; the XSD puts normal_status after the ranges and units first.
        var quantity = new DvQuantity
        {
            Precision = 0,
            Units = "mm[Hg]",
            Magnitude = 120,
            NormalStatus = new CodePhrase { CodeString = "N", TerminologyId = new TerminologyId { Value = "openehr_normal_statuses" } },
        };

        var xml = OpenEhrXml.Serialize(quantity);

        xml.ShouldBe(
            Declaration
            + $"<dv_quantity {Namespaces} xsi:type=\"DV_QUANTITY\">"
            + "<normal_status><terminology_id><value>openehr_normal_statuses</value></terminology_id><code_string>N</code_string></normal_status>"
            + "<magnitude>120</magnitude><units>mm[Hg]</units><precision>0</precision></dv_quantity>");
        ItsXmlSchemas.Validate(xml).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnElement_WhenSerialized_ThenTheLocatablePrefixComesFirstAndArchetypeNodeIdIsAnAttribute()
    {
        var element = new Element
        {
            Value = new DvBoolean { Value = true },
            ArchetypeNodeId = "at0001",
            Uid = new HierObjectId { Value = "8b4e0f4a-7e0c-4a6f-9c6e-0c1f1d2b3a4c" },
            Name = new DvText { Value = "Flag" },
        };

        var xml = OpenEhrXml.Serialize(element);

        xml.ShouldBe(
            Declaration
            + $"<element {Namespaces} xsi:type=\"ELEMENT\" archetype_node_id=\"at0001\">"
            + "<name><value>Flag</value></name>"
            + "<uid xsi:type=\"HIER_OBJECT_ID\"><value>8b4e0f4a-7e0c-4a6f-9c6e-0c1f1d2b3a4c</value></uid>"
            + "<value xsi:type=\"DV_BOOLEAN\"><value>true</value></value></element>");
        ItsXmlSchemas.Validate(xml).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnElementWithValueAndNullFlavour_WhenSerialized_ThenValueComesBeforeNullFlavourAndNullReason()
    {
        // RM order is null_flavour, value, null_reason.
        var element = new Element
        {
            ArchetypeNodeId = "at0001",
            Name = new DvText { Value = "n" },
            NullReason = new DvText { Value = "r" },
            NullFlavour = new DvCodedText { Value = "unknown", DefiningCode = new CodePhrase { CodeString = "253", TerminologyId = new TerminologyId { Value = "openehr" } } },
            Value = new DvBoolean { Value = false },
        };

        var names = ChildNames(OpenEhrXml.Serialize(element));

        names.ShouldBe(["name", "value", "null_flavour", "null_reason"]);
    }

    [Fact]
    public void GivenAnObjectRef_WhenSerialized_ThenIdComesFirst()
    {
        var reference = new ObjectRef { Namespace = "local", Type = "EHR", Id = new HierObjectId { Value = "e1" } };

        var xml = OpenEhrXml.Serialize(reference);

        xml.ShouldBe(
            Declaration
            + $"<object_ref {Namespaces} xsi:type=\"OBJECT_REF\">"
            + "<id xsi:type=\"HIER_OBJECT_ID\"><value>e1</value></id><namespace>local</namespace><type>EHR</type></object_ref>");
        ItsXmlSchemas.Validate(xml).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnObservation_WhenSerialized_ThenSubjectAndProviderPrecedeOtherParticipations()
    {
        // RM order is language, encoding, other_participations, workflow_id, subject, provider.
        var observation = new Observation
        {
            Name = new DvText { Value = "o" },
            Language = Code("ISO_639-1", "en"),
            Encoding = Code("IANA_character-sets", "UTF-8"),
            OtherParticipations = [new Participation { Function = new DvText { Value = "f" }, Performer = new PartySelf() }],
            WorkflowId = new ObjectRef { Namespace = "local", Type = "W", Id = new HierObjectId { Value = "w" } },
            Subject = new PartySelf(),
            Provider = new PartySelf(),
            Protocol = new ItemTree { Name = new DvText { Value = "p" } },
            GuidelineId = new ObjectRef { Namespace = "local", Type = "G", Id = new HierObjectId { Value = "g" } },
            Data = new History<ItemStructure> { Name = new DvText { Value = "h" } },
        };

        var names = ChildNames(OpenEhrXml.Serialize(observation));

        names.ShouldBe(["name", "language", "encoding", "subject", "provider", "other_participations", "workflow_id", "protocol", "guideline_id", "data"]);
    }

    [Fact]
    public void GivenAComposition_WhenSerialized_ThenComposerPrecedesContext()
    {
        var composition = new Composition
        {
            Context = new EventContext { StartTime = new DvDateTime { Value = "2020-01-01T00:00:00Z" } },
            Composer = new PartySelf(),
            Category = new DvCodedText { Value = "event", DefiningCode = Code("openehr", "433") },
            Territory = Code("ISO_3166-1", "DE"),
            Language = Code("ISO_639-1", "de"),
            Name = new DvText { Value = "c" },
        };

        var names = ChildNames(OpenEhrXml.Serialize(composition));

        names.ShouldBe(["name", "language", "territory", "category", "composer", "context"]);
    }

    [Fact]
    public void GivenAnOriginalVersion_WhenSerialized_ThenTheVersionPrefixPrecedesUidAndDataAlwaysCarriesXsiType()
    {
        var version = new OriginalVersion<Composition>
        {
            LifecycleState = new DvCodedText { Value = "complete", DefiningCode = Code("openehr", "532") },
            Data = new Composition { Name = new DvText { Value = "c" } },
            Uid = new ObjectVersionId { Value = "8b4e0f4a-7e0c-4a6f-9c6e-0c1f1d2b3a4c::local::1" },
            CommitAudit = new AuditDetails { SystemId = "local" },
            Contribution = new ObjectRef { Namespace = "local", Type = "CONTRIBUTION", Id = new HierObjectId { Value = "c1" } },
        };

        var root = XDocument.Parse(OpenEhrXml.Serialize(version)).Root!;

        root.Name.ShouldBe(V2 + "version");
        ((string?)root.Attribute(XsiType)).ShouldBe("ORIGINAL_VERSION");
        root.Elements().Select(e => e.Name.LocalName).ShouldBe(["contribution", "commit_audit", "uid", "data", "lifecycle_state"]);
        ((string?)root.Element(V2 + "data")!.Attribute(XsiType)).ShouldBe("COMPOSITION");
    }

    [Fact]
    public void GivenSlotsWhoseRuntimeTypeEqualsTheXsdType_WhenSerialized_ThenXsiTypeIsOmittedThereAndWrittenElsewhere()
    {
        var quantity = new DvQuantity
        {
            Magnitude = 1,
            Units = "1",
            NormalRange = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 0, Units = "1" }, LowerUnbounded = false, UpperUnbounded = true },
        };
        var observation = new Observation
        {
            Name = new DvCodedText { Value = "coded", DefiningCode = Code("local", "at0000") },
            Data = new History<ItemStructure> { Events = [new PointEvent<ItemStructure> { Name = new DvText { Value = "e" } }] },
        };

        var quantityRoot = XDocument.Parse(OpenEhrXml.Serialize(quantity)).Root!;
        var observationRoot = XDocument.Parse(OpenEhrXml.Serialize(observation)).Root!;

        // The XSD declares DV_INTERVAL.lower as DV_ORDERED, so a DV_QUANTITY bound needs xsi:type although the RM declares DV_QUANTITY.
        var normalRange = quantityRoot.Element(V2 + "normal_range")!;
        normalRange.Attribute(XsiType).ShouldBeNull();
        ((string?)normalRange.Element(V2 + "lower")!.Attribute(XsiType)).ShouldBe("DV_QUANTITY");
        ((string?)observationRoot.Element(V2 + "name")!.Attribute(XsiType)).ShouldBe("DV_CODED_TEXT");
        var data = observationRoot.Element(V2 + "data")!;
        data.Attribute(XsiType).ShouldBeNull();
        ((string?)data.Element(V2 + "events")!.Attribute(XsiType)).ShouldBe("POINT_EVENT");
        data.Element(V2 + "events")!.Element(V2 + "name")!.Attribute(XsiType).ShouldBeNull();
    }

    public static TheoryData<object, string> RootElementNames() => new()
    {
        { new Composition(), "composition" },
        { new OriginalVersion<Composition>(), "version" },
        { new ImportedVersion<Composition>(), "version" },
        { new ItemTree(), "items" },
        { new ItemSingle(), "items" },
        { new Extract(), "extract" },
        { new ExtractRequest(), "extract_request" },
        { new EhrStatus(), "ehr_status" },
        { new Folder(), "folder" },
        { new Contribution(), "contribution" },
        { new PartyIdentified(), "party_identified" },
        { new AuditDetails(), "audit_details" },
        { new DvInterval<DvQuantity>(), "dv_interval" },
        { new XVersionedObject<object>(), "versioned_object" },
        { new XVersionedComposition(), "versioned_object" },
        { new XVersionedEhrAccess(), "versioned_object" },
        { new XVersionedEhrStatus(), "versioned_object" },
        { new XVersionedFolder(), "versioned_object" },
        { new XVersionedParty(), "versioned_object" },
    };

    [Theory]
    [MemberData(nameof(RootElementNames))]
    public void GivenARoot_WhenSerialized_ThenItsElementIsNamedByTheDocumentRulesAndCarriesXsiType(object value, string expectedName)
    {
        var root = XDocument.Parse(OpenEhrXml.Serialize(value)).Root!;

        root.Name.ShouldBe(V2 + expectedName);
        RmTypeRegistry.TryGetByClrType(value.GetType(), out var info).ShouldBeTrue();
        ((string?)root.Attribute(XsiType)).ShouldBe(info.RmGenericName);
    }

    [Fact]
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Root element names are lower-case RM type names by definition; nothing is compared case-insensitively.")]
    public void GivenEveryRegisteredTypeWithAnXsdComplexType_WhenWrittenAsARoot_ThenItsRootIsTheDeclaredGlobalElementOrItsLowerCaseName()
    {
        // Every global element documents/*.xsd declare must be the root of at least one registered type, so a new declared
        // element (or a family whose writer mapping is missing, as versioned_object was) fails here.
        var withComplexType = ItsXmlSchemas.ComplexTypeNames().ToHashSet(StringComparer.Ordinal);
        var declaredRootsUsed = new HashSet<string>(StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (var type in RmTypeRegistry.All.Where(t => !t.IsEnumeration && !t.IsAbstract && withComplexType.Contains(t.RmGenericName)))
        {
            var declared = ItsXmlSchemas.DeclaredRootElement(type.RmGenericName);
            var expected = declared ?? type.RmGenericName.ToLowerInvariant();

            // The writer's root naming rule itself: an empty instance of some types cannot be written (TERM_MAPPING.match is '\0').
            var actual = RmXml.RootElementName(type);

            if (actual != expected)
            {
                wrong.Add($"{type.RmName}: {actual}, expected {expected}");
            }

            if (declared is not null)
            {
                declaredRootsUsed.Add(declared);
            }
        }

        wrong.ShouldBeEmpty();
        declaredRootsUsed.Order(StringComparer.Ordinal).ShouldBe(ItsXmlSchemas.GlobalElementNames());
    }

    [Fact]
    public void GivenAnEnumerationRoot_WhenSerialized_ThenItsRmValueIsTheText()
    {
        OpenEhrXml.Serialize(ProportionKind.PkPercent)
            .ShouldBe($"{Declaration}<proportion_kind {Namespaces} xsi:type=\"PROPORTION_KIND\">2</proportion_kind>");
        OpenEhrXml.Serialize(ViewStatus.Inactive)
            .ShouldBe($"{Declaration}<view_status {Namespaces} xsi:type=\"VIEW_STATUS\">inactive</view_status>");
    }

    [Fact]
    public void GivenAStringHash_WhenSerialized_ThenEachEntryIsARepeatedElementWithItsKeyInId()
    {
        var item = new GenericContentItem
        {
            ArchetypeNodeId = "at0001",
            Name = new DvText { Value = "n" },
            IsPrimary = true,
            OtherDetails = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" },
        };

        var xml = OpenEhrXml.Serialize(item);

        xml.ShouldContain("<is_primary>true</is_primary><other_details id=\"a\">1</other_details><other_details id=\"b\">2</other_details>");
        ItsXmlSchemas.Validate(xml).ShouldBeEmpty();
    }

    [Fact]
    public void GivenHashesOfStringsAndRmObjects_WhenSerialized_ThenEntriesCarryIdAndObjectValuesAreChildElements()
    {
        var description = new ResourceDescription
        {
            Details = new Dictionary<string, ResourceDescriptionItem> { ["en"] = new() { Purpose = "Test" } },
            LifecycleState = "published",
            OriginalAuthor = new Dictionary<string, string> { ["name"] = "A. Author", ["email"] = "a@example.org" },
        };

        var xml = OpenEhrXml.Serialize(description);

        xml.ShouldBe(
            Declaration
            + $"<resource_description {Namespaces} xsi:type=\"RESOURCE_DESCRIPTION\">"
            + "<original_author id=\"name\">A. Author</original_author><original_author id=\"email\">a@example.org</original_author>"
            + "<lifecycle_state>published</lifecycle_state><details id=\"en\"><purpose>Test</purpose></details></resource_description>");
    }

    public static TheoryData<object, string, string> AnySlotPrimitives() => new()
    {
        { "text", "xs:string", "text" },
        { true, "xs:boolean", "true" },
        { 42, "xs:int", "42" },
        { 3_000_000_000L, "xs:long", "3000000000" },
        { 0.5d, "xs:double", "0.5" },
        { 1d, "xs:double", "1" },
        { 'c', "xs:string", "c" },
        { ProportionKind.PkPercent, "xs:int", "2" },
        { ViewStatus.Inactive, "xs:string", "inactive" },
    };

    [Theory]
    [MemberData(nameof(AnySlotPrimitives))]
    public void GivenAPrimitiveInAnAnySlot_WhenSerialized_ThenItCarriesAnXsdBuiltInXsiType(object reference, string xsiType, string text)
    {
        var xml = OpenEhrXml.Serialize(new ResourceUsage { Reference = reference });

        xml.ShouldBe($"{Declaration}<resource_usage {Namespaces} xsi:type=\"RESOURCE_USAGE\"><reference {XsDeclaration} xsi:type=\"{xsiType}\">{text}</reference></resource_usage>");
    }

    [Fact]
    public void GivenAnRmObjectInAnAnySlot_WhenSerialized_ThenItCarriesItsRmXsiType()
    {
        var xml = OpenEhrXml.Serialize(new ResourceUsage { Reference = new DvText { Value = "x" } });

        xml.ShouldBe($"{Declaration}<resource_usage {Namespaces} xsi:type=\"RESOURCE_USAGE\"><reference xsi:type=\"DV_TEXT\"><value>x</value></reference></resource_usage>");
    }

    [Fact]
    public void GivenLineEndsAndWhitespace_WhenSerialized_ThenCarriageReturnsAreEntitizedAndEverythingElseIsKept()
    {
        var text = new DvText { Value = "a\r\nb\rc\n" };
        var blank = new DvText { Value = " \t\n " };
        var element = new Element { ArchetypeNodeId = "a\r\n\tb" };
        var details = new TranslationDetails { Author = new Dictionary<string, string> { ["k\n"] = "v" } };

        OpenEhrXml.Serialize(text).ShouldBe($"{Declaration}<dv_text {Namespaces} xsi:type=\"DV_TEXT\"><value>a&#xD;\nb&#xD;c\n</value></dv_text>");
        OpenEhrXml.Serialize(blank).ShouldBe($"{Declaration}<dv_text {Namespaces} xsi:type=\"DV_TEXT\"><value> \t\n </value></dv_text>");
        OpenEhrXml.Serialize(element).ShouldBe($"{Declaration}<element {Namespaces} xsi:type=\"ELEMENT\" archetype_node_id=\"a&#xD;&#xA;&#x9;b\" />");
        OpenEhrXml.Serialize(details).ShouldContain("<author id=\"k&#xA;\">v</author>");
    }

    [Theory]
    [InlineData("2020-01")]
    [InlineData("2021-07-01T10:00:00.123456789+05:30")]
    [InlineData("20210701T100000,5Z")]
    public void GivenATemporalValue_WhenSerialized_ThenTheLexicalStringIsWrittenByteForByte(string value)
    {
        var xml = OpenEhrXml.Serialize(new DvDateTime { Value = value });

        xml.ShouldBe($"{Declaration}<dv_date_time {Namespaces} xsi:type=\"DV_DATE_TIME\"><value>{value}</value></dv_date_time>");
    }

    [Fact]
    public void GivenEmptyOptionalAndMandatoryContainers_WhenSerialized_ThenNothingIsWrittenForThem()
    {
        var text = new DvText { Value = "x", Mappings = [] };
        var cluster = new Cluster { Items = [] };
        var description = new ResourceDescription { OriginalAuthor = [], Details = [], OtherDetails = [] };
        var multimedia = new DvMultimedia { Data = [], Size = 0 };

        OpenEhrXml.Serialize(text).ShouldBe($"{Declaration}<dv_text {Namespaces} xsi:type=\"DV_TEXT\"><value>x</value></dv_text>");
        OpenEhrXml.Serialize(cluster).ShouldBe($"{Declaration}<cluster {Namespaces} xsi:type=\"CLUSTER\" />");
        OpenEhrXml.Serialize(description).ShouldBe($"{Declaration}<resource_description {Namespaces} xsi:type=\"RESOURCE_DESCRIPTION\" />");
        OpenEhrXml.Serialize(multimedia).ShouldBe($"{Declaration}<dv_multimedia {Namespaces} xsi:type=\"DV_MULTIMEDIA\"><size>0</size></dv_multimedia>");
    }

    [Theory]
    [InlineData(120d, "120")]
    [InlineData(0.1d, "0.1")]
    [InlineData(-2.5d, "-2.5")]
    [InlineData(1e21d, "1E+21")]
    public void GivenARealMagnitude_WhenSerialized_ThenTheShortestRoundTripFormIsWritten(double magnitude, string expected)
    {
        var xml = OpenEhrXml.Serialize(new DvQuantity { Magnitude = magnitude, Units = "1" });

        xml.ShouldContain($"<magnitude>{expected}</magnitude>");
    }

    [Fact]
    public void GivenAnIntegerInAnObjectTypedRealSlot_WhenSerialized_ThenItIsWrittenAsAReal()
    {
        var xml = OpenEhrXml.Serialize(new DvCount { Magnitude = 9_007_199_254_740_993L, Accuracy = 2 });

        xml.ShouldBe($"{Declaration}<dv_count {Namespaces} xsi:type=\"DV_COUNT\"><accuracy>2</accuracy><magnitude>9007199254740993</magnitude></dv_count>");
    }

    [Fact]
    public void GivenAnOctetArray_WhenSerialized_ThenItIsBase64InItsXsdPosition()
    {
        var multimedia = new DvMultimedia { Size = 3, Data = [0x00, 0xFF, 0x10], MediaType = Code("IANA_media-types", "text/plain") };

        var xml = OpenEhrXml.Serialize(multimedia);

        xml.ShouldContain("<data>AP8Q</data><media_type>");
        xml.ShouldContain("</media_type><size>3</size>");
    }

    [Fact]
    public void GivenAnRmObject_WhenSerializedToUtf8Bytes_ThenTheBytesAreTheStringWithoutAByteOrderMark()
    {
        var text = new DvText { Value = "é" };

        var bytes = OpenEhrXml.SerializeToUtf8Bytes(text);

        bytes[0].ShouldBe((byte)'<');
        Encoding.UTF8.GetString(bytes).ShouldBe(OpenEhrXml.Serialize(text));
        Encoding.UTF8.GetString(bytes).ShouldBe($"{Declaration}<dv_text {Namespaces} xsi:type=\"DV_TEXT\"><value>é</value></dv_text>");
    }

    [Fact]
    public void GivenTheV1Profile_WhenSerialized_ThenOnlyTheNamespaceUriDiffersFromV2()
    {
        var usage = new ResourceUsage { Reference = 1, Type = new DvCodedText { Value = "t", DefiningCode = Code("local", "at1") } };

        var v1 = OpenEhrXml.Serialize(usage, OpenEhrXmlNamespace.V1);

        v1.ShouldBe(OpenEhrXml.Serialize(usage).Replace(OpenEhrXml.V2NamespaceUri, OpenEhrXml.V1NamespaceUri, StringComparison.Ordinal));
        v1.ShouldContain("xmlns=\"http://schemas.openehr.org/v1\"");
        Encoding.UTF8.GetString(OpenEhrXml.SerializeToUtf8Bytes(usage, OpenEhrXmlNamespace.V1)).ShouldBe(v1);
    }

    [Fact]
    public void GivenTheDefaultProfile_WhenSerialized_ThenItIsV2()
    {
        default(OpenEhrXmlNamespace).ShouldBe(OpenEhrXmlNamespace.V2);
        OpenEhrXml.Serialize(new DvText { Value = "x" }).ShouldBe(OpenEhrXml.Serialize(new DvText { Value = "x" }, OpenEhrXmlNamespace.V2));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void GivenExtractSpecs_WhenSerialized_ThenEachXsdRenamedElementCarriesItsOwnAttributeValue(bool revisionHistory, bool data)
    {
        // The XSD names these three elements includes_*; the RM attributes are include_*. Opposite values for the two
        // EXTRACT_VERSION_SPEC flags catch a swap of their RM sources, which the layout guard cannot see.
        var spec = new ExtractSpec
        {
            IncludeMultimedia = data,
            LinkDepth = 2,
            Priority = 1,
            VersionSpec = new ExtractVersionSpec { IncludeAllVersions = false, IncludeRevisionHistory = revisionHistory, IncludeData = data },
        };

        var xml = OpenEhrXml.Serialize(spec);

        xml.ShouldBe(
            Declaration
            + $"<extract_spec {Namespaces} xsi:type=\"EXTRACT_SPEC\">"
            + $"<includes_multimedia>{Text(data)}</includes_multimedia><link_depth>2</link_depth>"
            + "<version_spec><include_all_versions>false</include_all_versions>"
            + $"<includes_revision_history>{Text(revisionHistory)}</includes_revision_history><includes_data>{Text(data)}</includes_data></version_spec>"
            + "<priority>1</priority></extract_spec>");
    }

    [Fact]
    public void GivenASupplementaryCharacter_WhenSerialized_ThenTheSurrogatePairIsKeptInElementTextAndAttributes()
    {
        // U+1F600 is a valid XML character held as a UTF-16 surrogate pair; only unpaired surrogates are errors.
        const string Grinning = "\U0001F600";
        var text = new DvText { Value = $"a{Grinning}b" };
        var element = new Element { ArchetypeNodeId = $"at{Grinning}" };

        var textXml = OpenEhrXml.Serialize(text);
        var elementBytes = OpenEhrXml.SerializeToUtf8Bytes(element);

        textXml.ShouldBe($"{Declaration}<dv_text {Namespaces} xsi:type=\"DV_TEXT\"><value>a{Grinning}b</value></dv_text>");
        Encoding.UTF8.GetString(elementBytes).ShouldBe($"{Declaration}<element {Namespaces} xsi:type=\"ELEMENT\" archetype_node_id=\"at{Grinning}\" />");
        elementBytes.AsSpan().IndexOf(new byte[] { 0xF0, 0x9F, 0x98, 0x80 }).ShouldBeGreaterThan(0);
    }

    private static string Text(bool value) => value ? "true" : "false";

    private static CodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    private static List<string> ChildNames(string xml) =>
        [.. XDocument.Parse(xml).Root!.Elements().Select(e => e.Name.LocalName)];
}
