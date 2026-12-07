// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// <see cref="RmValidator.Validate"/> selects rules by RM conformance and then reads the owner through its CLR class
/// (a DV_PROPORTION as <see cref="DvProportion"/>, ...). That is sound only while every registered type that conforms to such
/// an owner is a CLR subclass of it; RM-only ancestors such as PROPORTION_KIND are never rule owners.
/// </summary>
public class RmValidatorRuleOwnerTests
{
    [Theory]
    [InlineData("DV_AMOUNT")]
    [InlineData("DV_PROPORTION")]
    [InlineData("DV_MULTIMEDIA")]
    [InlineData("PARTY_IDENTIFIED")]
    public void GivenRuleOwnerReadThroughItsClrClass_WhenConformingTypesAreListed_ThenEachIsAClrSubclass(string owner)
    {
        var ownerClrType = RmTypeRegistry.Get(owner).ClrType;
        var conforming = RmTypeRegistry.All.Where(type => type.Conforms(owner)).ToList();

        conforming.ShouldNotBeEmpty();
        conforming.Where(type => !ownerClrType.IsAssignableFrom(type.ClrType)).Select(type => type.RmName).ShouldBeEmpty();
    }
}
