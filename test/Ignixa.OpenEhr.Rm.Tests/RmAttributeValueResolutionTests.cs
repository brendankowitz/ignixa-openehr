// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// Owner-aware resolution of a value's RM type name (a canonical-JSON <c>_type</c>) into the logical
/// RM type the value has and the storage closure the attribute's CLR property can hold.
/// </summary>
public class RmAttributeValueResolutionTests
{
    [Theory]
    [InlineData("DV_INTERVAL<DV_QUANTITY>")]
    [InlineData("DV_INTERVAL")]
    [InlineData("DV_INTERVAL < DV_QUANTITY >")]
    public void GivenDvQuantityNormalRange_WhenIntervalResolved_ThenLogicalIsTheQuantityIntervalAndStorageTheOrderedOne(string valueRmType)
    {
        var attribute = RmTypeRegistry.Get("DV_QUANTITY").FindAttribute("normal_range")!;

        attribute.TryResolveValueType(valueRmType, out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe("DV_INTERVAL<DV_QUANTITY>");
        resolution.Storage.RmName.ShouldBe("DV_INTERVAL<DV_ORDERED>");
    }

    [Fact]
    public void GivenResolvedNormalRange_WhenBuiltThroughStorageAndSetOnTheOwner_ThenLogicalCarriesTheNestedConstraintAndTheValueReadsBack()
    {
        var owner = RmTypeRegistry.Get("DV_QUANTITY");
        var attribute = owner.FindAttribute("normal_range")!;
        attribute.TryResolveValueType("DV_INTERVAL<DV_QUANTITY>", out var resolution).ShouldBeTrue();

        resolution!.Logical.FindAttribute("lower")!.RmTypeName.ShouldBe("DV_QUANTITY");
        resolution.Storage.FindAttribute("lower")!.RmTypeName.ShouldBe("DV_ORDERED");
        var range = resolution.Storage.Create();
        resolution.Storage.FindAttribute("lower")!.Set(range, new DvQuantity { Magnitude = 3.5, Units = "mmol/l" });
        var quantity = owner.Create();
        attribute.Set(quantity, range);

        var stored = attribute.Get(quantity).ShouldBeOfType<DvInterval<DvOrdered>>();
        stored.Lower.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(3.5);
    }

    [Theory]
    [InlineData("HISTORY<ITEM_TREE>", "HISTORY<ITEM_TREE>")]
    [InlineData("HISTORY", "HISTORY<ITEM_STRUCTURE>")]
    public void GivenObservationData_WhenHistoryResolved_ThenStorageIsHistoryOfItemStructureAndRoundTrips(string valueRmType, string logical)
    {
        var owner = RmTypeRegistry.Get("OBSERVATION");
        var attribute = owner.FindAttribute("data")!;

        attribute.TryResolveValueType(valueRmType, out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe(logical);
        resolution.Storage.RmName.ShouldBe("HISTORY<ITEM_STRUCTURE>");
        var instance = owner.Create();
        var value = resolution.Storage.Create();
        attribute.Set(instance, value);
        attribute.Get(instance).ShouldBeSameAs(value);
    }

    [Fact]
    public void GivenHistoryOfItemTreeEvents_WhenBarePointEventResolved_ThenPointEventOfItemTreeIsStoredInTheList()
    {
        var owner = RmTypeRegistry.Get("HISTORY<ITEM_TREE>");
        var attribute = owner.FindAttribute("events")!;

        attribute.TryResolveValueType("POINT_EVENT", out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe("POINT_EVENT<ITEM_TREE>");
        resolution.Storage.ShouldBeSameAs(resolution.Logical);
        var instance = owner.Create();
        var events = new List<Event<ItemTree>> { (Event<ItemTree>)resolution.Storage.Create() };
        attribute.Set(instance, events);
        attribute.Get(instance).ShouldBeSameAs(events);
        events[0].ShouldBeOfType<PointEvent<ItemTree>>();
    }

    [Theory]
    [InlineData("ORIGINAL_VERSION", "ORIGINAL_VERSION<X_CONTRIBUTION>", typeof(OriginalVersion<XContribution>))]
    [InlineData("IMPORTED_VERSION<X_CONTRIBUTION>", "IMPORTED_VERSION<X_CONTRIBUTION>", typeof(ImportedVersion<XContribution>))]
    public void GivenXContributionVersions_WhenConcreteVersionResolved_ThenItsClosureOverXContributionIsStoredInTheList(
        string valueRmType,
        string resolvedRmName,
        Type resolvedClrType)
    {
        var owner = RmTypeRegistry.Get("X_CONTRIBUTION");
        var attribute = owner.FindAttribute("versions")!;

        attribute.TryResolveValueType(valueRmType, out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe(resolvedRmName);
        resolution.Storage.ClrType.ShouldBe(resolvedClrType);
        var instance = owner.Create();
        var versions = new List<Version<XContribution>> { (Version<XContribution>)resolution.Storage.Create() };
        attribute.Set(instance, versions);
        attribute.Get(instance).ShouldBeSameAs(versions);
    }

    [Theory]
    [InlineData("DV_QUANTITY", "normal_range", "DV_INTERVAL<DV_TEXT>")]
    [InlineData("DV_QUANTITY", "normal_range", "DV_INTERVAL<DV_COUNT>")]
    [InlineData("DV_QUANTITY", "normal_range", "DV_TEXT")]
    [InlineData("DV_QUANTITY", "normal_range", "NOT_AN_RM_TYPE")]
    [InlineData("DV_QUANTITY", "accuracy", "DV_TEXT")]
    [InlineData("OBSERVATION", "data", "ITEM_TREE")]
    [InlineData("HISTORY<ITEM_TREE>", "events", "HISTORY")]
    [InlineData("HISTORY<ITEM_TREE>", "events", "POINT_EVENT<ITEM_LIST>")]
    [InlineData("X_CONTRIBUTION", "versions", "IMPORTED_VERSION<COMPOSITION>")]
    [InlineData("GENERIC_CONTENT_ITEM", "item", "DV_TEXT")]
    public void GivenValueTypeTheAttributeCannotHold_WhenResolved_ThenFalse(string owner, string attributeName, string valueRmType)
    {
        var attribute = RmTypeRegistry.Get(owner).FindAttribute(attributeName)!;

        attribute.TryResolveValueType(valueRmType, out var resolution).ShouldBeFalse();
        resolution.ShouldBeNull();
    }

    [Theory]
    [InlineData("GENERIC_CONTENT_ITEM", "item", "COMPOSITION", "COMPOSITION")]
    [InlineData("ELEMENT", "value", "DV_QUANTITY", "DV_QUANTITY")]
    [InlineData("EXTRACT_CONTENT_ITEM", "item", "DV_TEXT", "DV_TEXT")]
    [InlineData("EXTRACT_CONTENT_ITEM", "item", "ORIGINAL_VERSION", "ORIGINAL_VERSION<Any>")]
    public void GivenValueTypeConformingToTheAttribute_WhenResolved_ThenLogicalAndStorageAreThatType(
        string owner,
        string attributeName,
        string valueRmType,
        string resolvedRmName)
    {
        var attribute = RmTypeRegistry.Get(owner).FindAttribute(attributeName)!;

        attribute.TryResolveValueType(valueRmType, out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe(resolvedRmName);
        resolution.Storage.ShouldBeSameAs(resolution.Logical);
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
