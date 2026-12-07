// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// <see cref="RmTypeInfo.TryResolveValueType"/>: resolving a value whose static type is the type itself (a
/// canonical-JSON document root), with the same rules as attribute resolution.
/// </summary>
public class RmTypeValueResolutionTests
{
    [Fact]
    public void GivenGenericStaticRoot_WhenBareGenericNameResolved_ThenTheStaticClosureIsUsedNotTheDefault()
    {
        var root = RmTypeRegistry.Get("ORIGINAL_VERSION<COMPOSITION>");

        root.TryResolveValueType("ORIGINAL_VERSION", out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe("ORIGINAL_VERSION<COMPOSITION>");
        resolution.Storage.RmName.ShouldBe("ORIGINAL_VERSION<COMPOSITION>");
        RmTypeRegistry.Get("ORIGINAL_VERSION").RmName.ShouldBe("ORIGINAL_VERSION<Any>");
    }

    [Fact]
    public void GivenWidestClosureAsStaticRoot_WhenNarrowerClosureResolved_ThenLogicalAndStorageDiffer()
    {
        var root = RmTypeRegistry.Get("DV_INTERVAL<DV_ORDERED>");

        root.TryResolveValueType("DV_INTERVAL<DV_QUANTITY>", out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe("DV_INTERVAL<DV_QUANTITY>");
        resolution.Storage.RmName.ShouldBe("DV_INTERVAL<DV_ORDERED>");
        resolution.Logical.FindAttribute("lower")!.RmTypeName.ShouldBe("DV_QUANTITY");
        root.ClrType.IsInstanceOfType(resolution.Storage.Create()).ShouldBeTrue();
    }

    [Theory]
    [InlineData("DATA_VALUE", "DV_TEXT", "DV_TEXT")]
    [InlineData("DATA_VALUE", "DV_CODED_TEXT", "DV_CODED_TEXT")]
    [InlineData("DATA_STRUCTURE", "HISTORY", "HISTORY<ITEM_STRUCTURE>")]
    [InlineData("COMPOSITION", "COMPOSITION", "COMPOSITION")]
    public void GivenStaticRoot_WhenConformingTypeResolved_ThenItIsBothLogicalAndStorage(string root, string valueType, string expected)
    {
        RmTypeRegistry.Get(root).TryResolveValueType(valueType, out var resolution).ShouldBeTrue();

        resolution!.Logical.RmName.ShouldBe(expected);
        resolution.Storage.RmName.ShouldBe(expected);
    }

    [Theory]
    [InlineData("ORIGINAL_VERSION<COMPOSITION>", "ORIGINAL_VERSION<EHR_STATUS>")]
    [InlineData("DV_TEXT", "DV_BOOLEAN")]
    [InlineData("DV_TEXT", "DATA_VALUE")]
    [InlineData("DV_TEXT", "NOT_A_TYPE")]
    [InlineData("HISTORY<ITEM_TREE>", "POINT_EVENT")]
    public void GivenStaticRoot_WhenUnknownOrNonConformingTypeResolved_ThenItFails(string root, string valueType)
    {
        RmTypeRegistry.Get(root).TryResolveValueType(valueType, out var resolution).ShouldBeFalse();

        resolution.ShouldBeNull();
    }
}
