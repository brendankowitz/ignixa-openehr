// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmTypeRegistryAncestryTests
{
    [Theory]
    [InlineData("LOCATABLE", true)]
    [InlineData("DATA_VALUE", true)]
    [InlineData("DV_QUANTIFIED", true)]
    [InlineData("VERSION<COMPOSITION>", true)]
    [InlineData("DV_QUANTITY", false)]
    [InlineData("ORIGINAL_VERSION<COMPOSITION>", false)]
    [InlineData("ELEMENT", false)]
    public void GivenRmType_WhenIsAbstractRead_ThenMatchesBmm(string rmTypeName, bool isAbstract)
    {
        RmTypeRegistry.Get(rmTypeName).IsAbstract.ShouldBe(isAbstract);
    }

    [Fact]
    public void GivenDvQuantity_WhenAncestorsListed_ThenTransitiveNearestFirst()
    {
        RmTypeRegistry.Get("DV_QUANTITY").Ancestors.ShouldBe(
            ["DV_AMOUNT", "DV_QUANTIFIED", "DV_ORDERED", "DATA_VALUE", "OPENEHR_DEFINITIONS", "BASIC_DEFINITIONS"]);
    }

    [Fact]
    public void GivenDvProportion_WhenAncestorsListed_ThenBothBmmAncestorsAppear()
    {
        RmTypeRegistry.Get("DV_PROPORTION").Ancestors.ShouldBe(
            ["PROPORTION_KIND", "DV_AMOUNT", "DV_QUANTIFIED", "DV_ORDERED", "DATA_VALUE", "OPENEHR_DEFINITIONS", "BASIC_DEFINITIONS"]);
        typeof(DvAmount).IsAssignableFrom(typeof(DvProportion)).ShouldBeTrue();
    }

    [Fact]
    public void GivenPointEventClosure_WhenAncestorsListed_ThenGenericAncestorIsClosedOverTheSameArgument()
    {
        RmTypeRegistry.Get("POINT_EVENT<ITEM_TREE>").Ancestors.ShouldBe(["EVENT<ITEM_TREE>", "LOCATABLE", "PATHABLE"]);
    }

    [Theory]
    [InlineData(typeof(VersionedComposition), typeof(VersionedObject<Composition>), "VERSIONED_COMPOSITION", "VERSIONED_OBJECT<COMPOSITION>")]
    [InlineData(typeof(VersionedEhrStatus), typeof(VersionedObject<EhrStatus>), "VERSIONED_EHR_STATUS", "VERSIONED_OBJECT<EHR_STATUS>")]
    [InlineData(typeof(VersionedEhrAccess), typeof(VersionedObject<EhrAccess>), "VERSIONED_EHR_ACCESS", "VERSIONED_OBJECT<EHR_ACCESS>")]
    [InlineData(typeof(VersionedFolder), typeof(VersionedObject<Folder>), "VERSIONED_FOLDER", "VERSIONED_OBJECT<FOLDER>")]
    [InlineData(typeof(XVersionedComposition), typeof(XVersionedObject<Composition>), "X_VERSIONED_COMPOSITION", "X_VERSIONED_OBJECT<COMPOSITION>")]
    [InlineData(typeof(XVersionedEhrStatus), typeof(XVersionedObject<EhrStatus>), "X_VERSIONED_EHR_STATUS", "X_VERSIONED_OBJECT<EHR_STATUS>")]
    [InlineData(typeof(XVersionedEhrAccess), typeof(XVersionedObject<EhrAccess>), "X_VERSIONED_EHR_ACCESS", "X_VERSIONED_OBJECT<EHR_ACCESS>")]
    [InlineData(typeof(XVersionedFolder), typeof(XVersionedObject<Folder>), "X_VERSIONED_FOLDER", "X_VERSIONED_OBJECT<FOLDER>")]
    public void GivenVersionedSpecialization_WhenInspected_ThenItsGenericAncestorIsBoundToTheVersionedContentType(
        Type clrType,
        Type boundAncestor,
        string rmName,
        string rmAncestor)
    {
        boundAncestor.IsAssignableFrom(clrType).ShouldBeTrue();
        RmTypeRegistry.Get(rmName).Ancestors.ShouldBe([rmAncestor]);
        RmTypeRegistry.Get(rmName).Conforms(rmAncestor).ShouldBeTrue();
    }

    [Fact]
    public void GivenXVersionedComposition_WhenVersionsAttributeRead_ThenElementTypeIsOriginalVersionOfComposition()
    {
        var versions = RmTypeRegistry.Get("X_VERSIONED_COMPOSITION").FindAttribute("versions")!;

        versions.RmTypeName.ShouldBe("ORIGINAL_VERSION<COMPOSITION>");
        versions.ClrType.ShouldBe(typeof(List<OriginalVersion<Composition>>));
    }

    [Fact]
    public void GivenXVersionedParty_WhenAncestorsListed_ThenItKeepsTheDefaultClosureBecausePartyIsNotGenerated()
    {
        RmTypeRegistry.Get("X_VERSIONED_PARTY").Ancestors.ShouldBe(["X_VERSIONED_OBJECT<Any>"]);
    }

    [Theory]
    [InlineData("DV_QUANTITY", "DV_QUANTITY", true)]
    [InlineData("DV_QUANTITY", "DV_ORDERED", true)]
    [InlineData("DV_QUANTITY", "DATA_VALUE", true)]
    [InlineData("DV_QUANTITY", "DV_TEXT", false)]
    [InlineData("POINT_EVENT<ITEM_TREE>", "EVENT", true)]
    [InlineData("POINT_EVENT<ITEM_TREE>", "EVENT < ITEM_TREE >", true)]
    [InlineData("POINT_EVENT<ITEM_TREE>", "POINT_EVENT", true)]
    [InlineData("POINT_EVENT<ITEM_TREE>", "HISTORY", false)]
    public void GivenRmType_WhenConformsChecked_ThenSelfAndAncestorsConform(string rmTypeName, string other, bool expected)
    {
        RmTypeRegistry.Get(rmTypeName).Conforms(other).ShouldBe(expected);
    }
}
