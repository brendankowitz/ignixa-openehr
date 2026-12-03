// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// Owner-aware resolution of a value's RM type name (a canonical-JSON <c>_type</c>) to a registered
/// type whose instances the attribute's CLR property can store.
/// </summary>
public class RmAttributeValueResolutionTests
{
    [Theory]
    [InlineData("DV_INTERVAL<DV_QUANTITY>")]
    [InlineData("DV_INTERVAL")]
    public void GivenDvQuantityNormalRange_WhenValueTypeResolved_ThenStorableClosureRoundTrips(string valueRmType)
    {
        var owner = RmTypeRegistry.Get("DV_QUANTITY");
        var attribute = owner.FindAttribute("normal_range")!;

        attribute.TryResolveValueType(valueRmType, out var valueType).ShouldBeTrue();

        valueType!.RmName.ShouldBe("DV_INTERVAL<DV_ORDERED>");
        var instance = owner.Create();
        var value = valueType.Create();
        attribute.Set(instance, value);
        attribute.Get(instance).ShouldBeSameAs(value);
    }

    [Fact]
    public void GivenObservationData_WhenHistoryOfItemTreeResolved_ThenHistoryOfItemStructureRoundTrips()
    {
        var owner = RmTypeRegistry.Get("OBSERVATION");
        var attribute = owner.FindAttribute("data")!;

        attribute.TryResolveValueType("HISTORY<ITEM_TREE>", out var valueType).ShouldBeTrue();

        valueType!.RmName.ShouldBe("HISTORY<ITEM_STRUCTURE>");
        var instance = owner.Create();
        var value = valueType.Create();
        attribute.Set(instance, value);
        attribute.Get(instance).ShouldBeSameAs(value);
    }

    [Fact]
    public void GivenHistoryOfItemTreeEvents_WhenBarePointEventResolved_ThenPointEventOfItemTreeIsStoredInTheList()
    {
        var owner = RmTypeRegistry.Get("HISTORY<ITEM_TREE>");
        var attribute = owner.FindAttribute("events")!;

        attribute.TryResolveValueType("POINT_EVENT", out var valueType).ShouldBeTrue();

        valueType!.RmName.ShouldBe("POINT_EVENT<ITEM_TREE>");
        var instance = owner.Create();
        var events = new List<Event<ItemTree>> { (Event<ItemTree>)valueType.Create() };
        attribute.Set(instance, events);
        attribute.Get(instance).ShouldBeSameAs(events);
        events[0].ShouldBeOfType<PointEvent<ItemTree>>();
    }

    [Theory]
    [InlineData("ORIGINAL_VERSION", "ORIGINAL_VERSION<X_CONTRIBUTION>", typeof(OriginalVersion<XContribution>))]
    [InlineData("IMPORTED_VERSION<COMPOSITION>", "IMPORTED_VERSION<X_CONTRIBUTION>", typeof(ImportedVersion<XContribution>))]
    public void GivenXContributionVersions_WhenConcreteVersionResolved_ThenItsClosureOverXContributionIsStoredInTheList(
        string valueRmType,
        string resolvedRmName,
        Type resolvedClrType)
    {
        var owner = RmTypeRegistry.Get("X_CONTRIBUTION");
        var attribute = owner.FindAttribute("versions")!;

        attribute.TryResolveValueType(valueRmType, out var valueType).ShouldBeTrue();

        valueType!.RmName.ShouldBe(resolvedRmName);
        valueType.ClrType.ShouldBe(resolvedClrType);
        var instance = owner.Create();
        var versions = new List<Version<XContribution>> { (Version<XContribution>)valueType.Create() };
        attribute.Set(instance, versions);
        attribute.Get(instance).ShouldBeSameAs(versions);
    }

    [Theory]
    [InlineData("DV_QUANTITY", "normal_range", "DV_TEXT")]
    [InlineData("DV_QUANTITY", "normal_range", "NOT_AN_RM_TYPE")]
    [InlineData("DV_QUANTITY", "accuracy", "DV_TEXT")]
    [InlineData("OBSERVATION", "data", "ITEM_TREE")]
    [InlineData("HISTORY<ITEM_TREE>", "events", "HISTORY")]
    [InlineData("GENERIC_CONTENT_ITEM", "item", "DV_TEXT")]
    public void GivenValueTypeTheAttributeCannotHold_WhenResolved_ThenFalse(string owner, string attributeName, string valueRmType)
    {
        var attribute = RmTypeRegistry.Get(owner).FindAttribute(attributeName)!;

        attribute.TryResolveValueType(valueRmType, out var valueType).ShouldBeFalse();
        valueType.ShouldBeNull();
    }

    [Theory]
    [InlineData("GENERIC_CONTENT_ITEM", "item", "COMPOSITION", "COMPOSITION")]
    [InlineData("ELEMENT", "value", "DV_QUANTITY", "DV_QUANTITY")]
    [InlineData("EXTRACT_CONTENT_ITEM", "item", "DV_TEXT", "DV_TEXT")]
    public void GivenNonGenericValueTypeConformingToTheAttribute_WhenResolved_ThenExactType(
        string owner,
        string attributeName,
        string valueRmType,
        string resolvedRmName)
    {
        var attribute = RmTypeRegistry.Get(owner).FindAttribute(attributeName)!;

        attribute.TryResolveValueType(valueRmType, out var valueType).ShouldBeTrue();

        valueType!.RmName.ShouldBe(resolvedRmName);
    }

    [Theory]
    [InlineData("DV_QUANTITY", "normal_range", typeof(DvInterval<DvOrdered>))]
    [InlineData("DV_QUANTITY", "magnitude", typeof(double))]
    [InlineData("DV_QUANTITY", "precision", typeof(int?))]
    [InlineData("HISTORY<ITEM_TREE>", "events", typeof(Event<ItemTree>))]
    [InlineData("DV_MULTIMEDIA", "data", typeof(byte))]
    [InlineData("AUTHORED_RESOURCE", "translations", typeof(TranslationDetails))]
    public void GivenAttribute_WhenElementClrTypeRead_ThenContainerElementOrPropertyType(string owner, string attributeName, Type elementClrType)
    {
        RmTypeRegistry.Get(owner).FindAttribute(attributeName)!.ElementClrType.ShouldBe(elementClrType);
    }
}
