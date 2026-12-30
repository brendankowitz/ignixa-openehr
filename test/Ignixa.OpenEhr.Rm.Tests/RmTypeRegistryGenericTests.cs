// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmTypeRegistryGenericTests
{
    /// <summary>RM primitive types: legal attribute types that are not registered classes.</summary>
    private static readonly HashSet<string> Primitives = new(StringComparer.Ordinal)
    {
        "Any", "Boolean", "Character", "Double", "Integer", "Integer64", "Octet", "Real", "String", "Uri",
        "Iso8601_date", "Iso8601_date_time", "Iso8601_duration", "Iso8601_time",
    };

    [Theory]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL<DV_QUANTITY>", typeof(DvInterval<DvQuantity>))]
    [InlineData("DV_INTERVAL < DV_QUANTITY >", "DV_INTERVAL<DV_QUANTITY>", typeof(DvInterval<DvQuantity>))]
    [InlineData("DV_INTERVAL<DV_DATE_TIME>", "DV_INTERVAL<DV_DATE_TIME>", typeof(DvInterval<DvDateTime>))]
    [InlineData("HISTORY<ITEM_TREE>", "HISTORY<ITEM_TREE>", typeof(History<ItemTree>))]
    [InlineData("ORIGINAL_VERSION<COMPOSITION>", "ORIGINAL_VERSION<COMPOSITION>", typeof(OriginalVersion<Composition>))]
    [InlineData("POINT_EVENT<ITEM_LIST>", "POINT_EVENT<ITEM_LIST>", typeof(PointEvent<ItemList>))]
    [InlineData("CITATION<COMPOSITION>", "CITATION<COMPOSITION>", typeof(Citation<Composition>))]
    [InlineData("VERSION<X_CONTRIBUTION>", "VERSION<X_CONTRIBUTION>", typeof(Version<XContribution>))]
    [InlineData("HISTORY", "HISTORY<ITEM_STRUCTURE>", typeof(History<ItemStructure>))]
    [InlineData("DV_INTERVAL", "DV_INTERVAL<DV_ORDERED>", typeof(DvInterval<DvOrdered>))]
    [InlineData("POINT_EVENT", "POINT_EVENT<ITEM_STRUCTURE>", typeof(PointEvent<ItemStructure>))]
    [InlineData("ORIGINAL_VERSION", "ORIGINAL_VERSION<Any>", typeof(OriginalVersion<object>))]
    [InlineData("DV_QUANTITY", "DV_QUANTITY", typeof(DvQuantity))]
    [InlineData("OBJECT_VERSION_ID", "OBJECT_VERSION_ID", typeof(ObjectVersionId))]
    public void GivenRmTypeName_WhenResolved_ThenCanonicalNameAndClosedClrType(string requested, string rmName, Type clrType)
    {
        RmTypeRegistry.TryGet(requested, out var info).ShouldBeTrue();

        info!.RmName.ShouldBe(rmName);
        info.ClrType.ShouldBe(clrType);
        RmTypeRegistry.Get(requested).ShouldBeSameAs(info);
    }

    [Theory]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL")]
    [InlineData("HISTORY<ITEM_TREE>", "HISTORY")]
    [InlineData("DV_QUANTITY", "DV_QUANTITY")]
    public void GivenRegisteredType_WhenGenericNameRead_ThenItIsTheNameWithoutArguments(string rmName, string genericName)
    {
        RmTypeRegistry.Get(rmName).RmGenericName.ShouldBe(genericName);
    }

    [Theory]
    [InlineData("NOT_AN_RM_TYPE")]
    [InlineData("PERSON")]
    [InlineData("DV_INTERVAL<PERSON>")]
    [InlineData("DV_INTERVAL<DV_TEXT>")]
    [InlineData("dv_quantity")]
    [InlineData("")]
    public void GivenUnknownRmTypeName_WhenTryGet_ThenFalse(string rmTypeName)
    {
        RmTypeRegistry.TryGet(rmTypeName, out var info).ShouldBeFalse();
        info.ShouldBeNull();
    }

    [Fact]
    public void GivenUnknownRmTypeName_WhenGet_ThenKeyNotFoundExceptionNamesTheType()
    {
        var exception = Should.Throw<KeyNotFoundException>(() => RmTypeRegistry.Get("NOT_AN_RM_TYPE"));

        exception.Message.ShouldContain("NOT_AN_RM_TYPE");
    }

    [Fact]
    public void GivenClosedClrType_WhenTryGetByClrType_ThenClosureInfo()
    {
        RmTypeRegistry.TryGetByClrType(typeof(History<ItemTree>), out var info).ShouldBeTrue();

        info!.RmName.ShouldBe("HISTORY<ITEM_TREE>");
        RmTypeRegistry.TryGetByClrType(typeof(string), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenEveryRegisteredType_WhenLookedUpByNameAndClrType_ThenSameInfo()
    {
        RmTypeRegistry.All.Count.ShouldBeGreaterThan(161);
        foreach (var info in RmTypeRegistry.All)
        {
            RmTypeRegistry.Get(info.RmName).ShouldBeSameAs(info);
            RmTypeRegistry.TryGetByClrType(info.ClrType, out var byClrType).ShouldBeTrue(info.RmName);
            byClrType.ShouldBeSameAs(info);
        }
    }

    [Fact]
    public void GivenEveryRegisteredType_WhenAncestorAndAttributeTypesResolved_ThenEachIsRegisteredOrPrimitive()
    {
        var unresolved = RmTypeRegistry.All
            .SelectMany(info => info.Ancestors.Select(a => $"{info.RmName} ancestor {a}")
                .Concat(info.Attributes
                    .Where(a => !Primitives.Contains(a.RmTypeName))
                    .Select(a => $"{info.RmName}.{a.Name} {a.RmTypeName}")))
            .Where(entry => !RmTypeRegistry.TryGet(entry[(entry.LastIndexOf(' ', StringComparison.Ordinal) + 1)..], out _))
            .ToList();

        unresolved.ShouldBeEmpty();
    }

    [Fact]
    public void GivenConstrainedParameter_WhenClosuresListed_ThenConstraintAndEveryDescendantAreRegistered()
    {
        var intervalClosures = RmTypeRegistry.All.Where(i => i.RmGenericName == "DV_INTERVAL").Select(i => i.RmName).Order(StringComparer.Ordinal);

        intervalClosures.ShouldBe(
        [
            "DV_INTERVAL<DV_ABSOLUTE_QUANTITY>", "DV_INTERVAL<DV_AMOUNT>", "DV_INTERVAL<DV_COUNT>", "DV_INTERVAL<DV_DATE>",
            "DV_INTERVAL<DV_DATE_TIME>", "DV_INTERVAL<DV_DURATION>", "DV_INTERVAL<DV_ORDERED>", "DV_INTERVAL<DV_ORDINAL>",
            "DV_INTERVAL<DV_PROPORTION>", "DV_INTERVAL<DV_QUANTIFIED>", "DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL<DV_SCALE>",
            "DV_INTERVAL<DV_TEMPORAL>", "DV_INTERVAL<DV_TIME>",
        ]);
    }

    [Fact]
    public void GivenUnconstrainedParameter_WhenClosuresListed_ThenAnyUsedArgumentsAndVersionableContentAreRegistered()
    {
        var versionClosures = RmTypeRegistry.All.Where(i => i.RmGenericName == "VERSION").Select(i => i.RmName).Order(StringComparer.Ordinal);

        versionClosures.ShouldBe(
        [
            "VERSION<Any>", "VERSION<COMPOSITION>", "VERSION<EHR_ACCESS>", "VERSION<EHR_STATUS>", "VERSION<FOLDER>", "VERSION<X_CONTRIBUTION>",
        ]);
    }
}
