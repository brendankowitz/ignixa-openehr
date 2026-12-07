// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>Public, generic-aware RM type conformance (generic arguments covariant).</summary>
public class RmTypeConformanceTests
{
    [Theory]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL<DV_ORDERED>")]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL < DV_ORDERED >")]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DV_INTERVAL")]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "DATA_VALUE")]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "Any")]
    [InlineData("HISTORY<ITEM_TREE>", "HISTORY<ITEM_STRUCTURE>")]
    public void GivenClosureWhoseArgumentsConformCovariantly_WhenChecked_ThenItConforms(string type, string target) =>
        RmTypeConformance.ConformsTo(RmTypeRegistry.Get(type), target).ShouldBeTrue();

    [Theory]
    [InlineData("DV_INTERVAL<DV_ORDERED>", "DV_INTERVAL<DV_QUANTITY>")]
    [InlineData("DV_INTERVAL<DV_COUNT>", "DV_INTERVAL<DV_QUANTITY>")]
    [InlineData("DV_QUANTITY", "DV_INTERVAL<DV_QUANTITY>")]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "NOT_AN_RM_TYPE")]
    public void GivenClosureThatDoesNotConform_WhenChecked_ThenItDoesNot(string type, string target) =>
        RmTypeConformance.ConformsTo(RmTypeRegistry.Get(type), target).ShouldBeFalse();

    [Theory]
    [InlineData("EVENT<bogus")]
    [InlineData("EVENT<ITEM_TREE>>")]
    [InlineData("EVENT<ITEM_TREE>trailing")]
    [InlineData("EVENT<>")]
    [InlineData("EVENT<,ITEM_TREE>")]
    [InlineData("EVENT<ITEM_TREE,>")]
    [InlineData("EVENT<ITEM_TREE<ITEM_TREE>")]
    [InlineData("Any<")]
    public void GivenMalformedTypeName_WhenChecked_ThenItDoesNotConform(string target) =>
        RmTypeConformance.ConformsTo(RmTypeRegistry.Get("POINT_EVENT<ITEM_TREE>"), target).ShouldBeFalse();

    [Fact]
    public void GivenCovariantClosure_WhenComparedWithTheNameBasedRule_ThenOnlyTheGenericAwareRuleAcceptsIt()
    {
        var quantityInterval = RmTypeRegistry.Get("DV_INTERVAL<DV_QUANTITY>");

        quantityInterval.Conforms("DV_INTERVAL<DV_ORDERED>").ShouldBeFalse();
        RmTypeConformance.ConformsTo(quantityInterval, "DV_INTERVAL<DV_ORDERED>").ShouldBeTrue();
    }

    [Fact]
    public void GivenNullArguments_WhenChecked_ThenTheyAreRejected()
    {
        Should.Throw<ArgumentNullException>(() => RmTypeConformance.ConformsTo(null!, "DATA_VALUE"));
        Should.Throw<ArgumentNullException>(() => RmTypeConformance.ConformsTo(RmTypeRegistry.Get("DV_QUANTITY"), null!));
    }
}
