// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// Attribute metadata spot checks. Expectations are read off the vendored BMM
/// (<c>openehr_rm_1.1.0.bmm.json</c>): order is inherited (root-most first) then own, each entry is
/// <c>name|RM type (element type for containers)|mandatory|container</c>.
/// </summary>
public class RmTypeRegistryAttributeTests
{
    private static readonly string[] LocatableAttributes =
    [
        "name|DV_TEXT|1|-",
        "archetype_node_id|String|1|-",
        "uid|UID_BASED_ID|0|-",
        "links|LINK|0|List",
        "archetype_details|ARCHETYPED|0|-",
        "feeder_audit|FEEDER_AUDIT|0|-",
    ];

    [Fact]
    public void GivenComposition_WhenAttributesListed_ThenLocatableAttributesFirstThenOwnInBmmOrder()
    {
        Describe("COMPOSITION").ShouldBe(
        [
            .. LocatableAttributes,
            "language|CODE_PHRASE|1|-",
            "territory|CODE_PHRASE|1|-",
            "category|DV_CODED_TEXT|1|-",
            "context|EVENT_CONTEXT|0|-",
            "composer|PARTY_PROXY|1|-",
            "content|CONTENT_ITEM|0|List",
        ]);
        var content = RmTypeRegistry.Get("COMPOSITION").FindAttribute("content")!;
        content.ClrType.ShouldBe(typeof(List<ContentItem>));
        content.CardinalityLower.ShouldBe(0);
        content.CardinalityUpper.ShouldBeNull();
    }

    [Fact]
    public void GivenObservation_WhenAttributesListed_ThenEntryAndCareEntryAttributesPrecedeHistoryData()
    {
        Describe("OBSERVATION").ShouldBe(
        [
            .. LocatableAttributes,
            "language|CODE_PHRASE|1|-",
            "encoding|CODE_PHRASE|1|-",
            "other_participations|PARTICIPATION|0|List",
            "workflow_id|OBJECT_REF|0|-",
            "subject|PARTY_PROXY|1|-",
            "provider|PARTY_PROXY|0|-",
            "protocol|ITEM_STRUCTURE|0|-",
            "guideline_id|OBJECT_REF|0|-",
            "data|HISTORY<ITEM_STRUCTURE>|1|-",
            "state|HISTORY<ITEM_STRUCTURE>|0|-",
        ]);
        RmTypeRegistry.Get("OBSERVATION").FindAttribute("data")!.ClrType.ShouldBe(typeof(History<ItemStructure>));
    }

    [Fact]
    public void GivenElement_WhenAttributesListed_ThenLocatableAttributesThenValueAttributes()
    {
        Describe("ELEMENT").ShouldBe(
        [
            .. LocatableAttributes,
            "null_flavour|DV_CODED_TEXT|0|-",
            "value|DATA_VALUE|0|-",
            "null_reason|DV_TEXT|0|-",
        ]);
    }

    [Fact]
    public void GivenDvQuantity_WhenAttributesListed_ThenRedefinedAttributesReportTheNarrowedRmType()
    {
        Describe("DV_QUANTITY").ShouldBe(
        [
            "normal_status|CODE_PHRASE|0|-",
            "normal_range|DV_INTERVAL<DV_QUANTITY>|0|-",
            "other_reference_ranges|REFERENCE_RANGE<DV_QUANTITY>|0|List",
            "magnitude_status|String|0|-",
            "accuracy|Real|0|-",
            "accuracy_is_percent|Boolean|0|-",
            "magnitude|Real|1|-",
            "precision|Integer|0|-",
            "units|String|1|-",
            "units_system|String|0|-",
            "units_display_name|String|0|-",
        ]);
    }

    [Theory]
    [InlineData("magnitude", typeof(double))]
    [InlineData("precision", typeof(int?))]
    [InlineData("units", typeof(string))]
    [InlineData("accuracy_is_percent", typeof(bool?))]
    [InlineData("accuracy", typeof(object))]
    [InlineData("normal_range", typeof(DvInterval<DvOrdered>))]
    [InlineData("other_reference_ranges", typeof(List<ReferenceRange<DvOrdered>>))]
    public void GivenDvQuantity_WhenAttributeClrTypeRead_ThenItIsTheDeclaredPropertyType(string attribute, Type clrType)
    {
        RmTypeRegistry.Get("DV_QUANTITY").FindAttribute(attribute)!.ClrType.ShouldBe(clrType);
    }

    [Fact]
    public void GivenOriginalVersionOfComposition_WhenAttributesListed_ThenDataIsClosedOverComposition()
    {
        Describe("ORIGINAL_VERSION<COMPOSITION>").ShouldBe(
        [
            "contribution|OBJECT_REF|1|-",
            "signature|String|0|-",
            "commit_audit|AUDIT_DETAILS|1|-",
            "uid|OBJECT_VERSION_ID|1|-",
            "preceding_version_uid|OBJECT_VERSION_ID|0|-",
            "other_input_version_uids|OBJECT_VERSION_ID|0|List",
            "lifecycle_state|DV_CODED_TEXT|1|-",
            "attestations|ATTESTATION|0|List",
            "data|COMPOSITION|0|-",
        ]);
        var info = RmTypeRegistry.Get("ORIGINAL_VERSION<COMPOSITION>");
        info.FindAttribute("uid")!.ClrType.ShouldBe(typeof(ObjectVersionId));
        info.FindAttribute("data")!.ClrType.ShouldBe(typeof(Composition));
        info.FindAttribute("attestations")!.ClrType.ShouldBe(typeof(List<Attestation>));
    }

    [Fact]
    public void GivenDvIntervalOfDvQuantity_WhenAttributesListed_ThenIntervalBoundsAreTypedByTheArgument()
    {
        Describe("DV_INTERVAL<DV_QUANTITY>").ShouldBe(
        [
            "lower|DV_QUANTITY|0|-",
            "upper|DV_QUANTITY|0|-",
            "lower_unbounded|Boolean|1|-",
            "upper_unbounded|Boolean|1|-",
            "lower_included|Boolean|1|-",
            "upper_included|Boolean|1|-",
        ]);
        var info = RmTypeRegistry.Get("DV_INTERVAL<DV_QUANTITY>");
        info.FindAttribute("lower")!.ClrType.ShouldBe(typeof(DvQuantity));
        info.FindAttribute("lower_unbounded")!.ClrType.ShouldBe(typeof(bool));
    }

    [Theory]
    [InlineData("REFERENCE_RANGE<DV_QUANTITY>", "range", "DV_INTERVAL<DV_QUANTITY>", typeof(DvInterval<DvQuantity>))]
    [InlineData("REFERENCE_RANGE<DV_ORDERED>", "range", "DV_INTERVAL<DV_ORDERED>", typeof(DvInterval<DvOrdered>))]
    [InlineData("IMPORTED_VERSION<COMPOSITION>", "item", "ORIGINAL_VERSION<COMPOSITION>", typeof(OriginalVersion<Composition>))]
    [InlineData("IMPORTED_VERSION<Any>", "item", "ORIGINAL_VERSION<Any>", typeof(OriginalVersion<object>))]
    public void GivenBareGenericPropertyTypeInGenericClass_WhenAttributeRead_ThenEnclosingParameterIsPassedThrough(
        string rmTypeName,
        string attribute,
        string attributeRmTypeName,
        Type clrType)
    {
        var info = RmTypeRegistry.Get(rmTypeName).FindAttribute(attribute)!;

        info.RmTypeName.ShouldBe(attributeRmTypeName);
        info.ClrType.ShouldBe(clrType);
    }

    [Fact]
    public void GivenHistoryOfItemTree_WhenEventsAttributeRead_ThenElementTypeIsTheClosedEvent()
    {
        var events = RmTypeRegistry.Get("HISTORY<ITEM_TREE>").FindAttribute("events")!;

        events.RmTypeName.ShouldBe("EVENT<ITEM_TREE>");
        events.ClrType.ShouldBe(typeof(List<Event<ItemTree>>));
        events.IsContainer.ShouldBeTrue();
        events.ContainerType.ShouldBe("List");
    }

    [Fact]
    public void GivenCreatedDvQuantity_WhenAttributesSetThroughRegistry_ThenGetAndClrPropertiesReturnTheValues()
    {
        var info = RmTypeRegistry.Get("DV_QUANTITY");
        var range = new DvInterval<DvOrdered> { LowerUnbounded = true };
        var instance = info.Create();

        info.FindAttribute("magnitude")!.Set(instance, 12.5);
        info.FindAttribute("precision")!.Set(instance, 1);
        info.FindAttribute("units")!.Set(instance, "mm[Hg]");
        info.FindAttribute("normal_range")!.Set(instance, range);

        var quantity = instance.ShouldBeOfType<DvQuantity>();
        quantity.Magnitude.ShouldBe(12.5);
        quantity.Precision.ShouldBe(1);
        quantity.Units.ShouldBe("mm[Hg]");
        quantity.NormalRange.ShouldBeSameAs(range);
        info.FindAttribute("magnitude")!.Get(instance).ShouldBe(12.5);
        info.FindAttribute("units")!.Get(instance).ShouldBe("mm[Hg]");
        info.FindAttribute("normal_range")!.Get(instance).ShouldBeSameAs(range);
    }

    [Fact]
    public void GivenCreatedGenericClosure_WhenContainerAttributeSet_ThenGetReturnsTheList()
    {
        var info = RmTypeRegistry.Get("HISTORY<ITEM_TREE>");
        var events = new List<Event<ItemTree>> { new PointEvent<ItemTree>() };
        var history = info.Create();

        info.FindAttribute("events")!.Set(history, events);

        history.ShouldBeOfType<History<ItemTree>>().Events.ShouldBeSameAs(events);
        info.FindAttribute("events")!.Get(history).ShouldBeSameAs(events);
    }

    [Fact]
    public void GivenNullForNonNullableValueAttribute_WhenSet_ThenArgumentNullException()
    {
        var info = RmTypeRegistry.Get("DV_QUANTITY");

        Should.Throw<ArgumentNullException>(() => info.FindAttribute("magnitude")!.Set(info.Create(), null));
    }

    [Theory]
    [InlineData("magnitude", false)]
    [InlineData("precision", true)]
    [InlineData("units", true)]
    [InlineData("normal_range", true)]
    [InlineData("other_reference_ranges", true)]
    public void GivenDvQuantityAttribute_WhenAcceptsNullRead_ThenOnlyMandatoryValueTypesRejectNull(string attribute, bool acceptsNull)
    {
        var info = RmTypeRegistry.Get("DV_QUANTITY");
        var instance = info.Create();
        var attributeInfo = info.FindAttribute(attribute)!;

        attributeInfo.AcceptsNull.ShouldBe(acceptsNull);
        if (acceptsNull)
        {
            attributeInfo.Set(instance, null);
            attributeInfo.Get(instance).ShouldBeNull();
        }
    }

    [Fact]
    public void GivenValueOfWrongType_WhenSet_ThenArgumentExceptionNamesTheAttribute()
    {
        var info = RmTypeRegistry.Get("DV_QUANTITY");

        var exception = Should.Throw<ArgumentException>(() => info.FindAttribute("units")!.Set(info.Create(), 42));

        exception.Message.ShouldContain("units");
    }

    [Theory]
    [InlineData("DATA_VALUE")]
    [InlineData("LOCATABLE")]
    [InlineData("VERSION<COMPOSITION>")]
    public void GivenAbstractType_WhenCreate_ThenInvalidOperationException(string rmTypeName)
    {
        var exception = Should.Throw<InvalidOperationException>(() => RmTypeRegistry.Get(rmTypeName).Create());

        exception.Message.ShouldContain(rmTypeName);
    }

    [Fact]
    public void GivenUnknownAttributeName_WhenFindAttribute_ThenNull()
    {
        RmTypeRegistry.Get("COMPOSITION").FindAttribute("not_an_attribute").ShouldBeNull();
    }

    private static List<string> Describe(string rmTypeName) =>
        [.. RmTypeRegistry.Get(rmTypeName).Attributes.Select(a => $"{a.Name}|{a.RmTypeName}|{(a.IsMandatory ? 1 : 0)}|{a.ContainerType ?? "-"}")];
}
