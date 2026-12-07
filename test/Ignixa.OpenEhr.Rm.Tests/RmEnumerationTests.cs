// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// BMM enumerations become C# enums registered as value types. Expectations are the pinned BMM's
/// <c>item_names</c> / <c>item_values</c>.
/// </summary>
public class RmEnumerationTests
{
    [Fact]
    public void GivenProportionKind_WhenInspected_ThenItIsAnIntEnumWithTheBmmItemValues()
    {
        typeof(ProportionKind).IsEnum.ShouldBeTrue();
        Enum.GetUnderlyingType(typeof(ProportionKind)).ShouldBe(typeof(int));
        Members(typeof(ProportionKind)).ShouldBe(
            ["PkRatio=0", "PkUnitary=1", "PkPercent=2", "PkFraction=3", "PkIntegerFraction=4"]);
    }

    [Fact]
    public void GivenViewStatus_WhenInspected_ThenItIsAnEnumWithTheBmmItemsInOrder()
    {
        typeof(ViewStatus).IsEnum.ShouldBeTrue();
        Members(typeof(ViewStatus)).ShouldBe(["Active=0", "Inactive=1"]);
    }

    [Fact]
    public void GivenProportionKindInRegistry_WhenRead_ThenItIsAnEnumerationWithIntegerRmValues()
    {
        var info = RmTypeRegistry.Get("PROPORTION_KIND");

        info.IsEnumeration.ShouldBeTrue();
        info.IsAbstract.ShouldBeFalse();
        info.ClrType.ShouldBe(typeof(ProportionKind));
        info.Attributes.ShouldBeEmpty();
        info.EnumerationItems.Select(i => $"{i.Name}={i.RmValue}:{i.RmValue.GetType().Name}").ShouldBe(
        [
            "pk_ratio=0:Int32", "pk_unitary=1:Int32", "pk_percent=2:Int32", "pk_fraction=3:Int32", "pk_integer_fraction=4:Int32",
        ]);
        info.EnumerationItems.Select(i => i.ClrValue.GetType()).Distinct().ShouldBe([typeof(ProportionKind)]);
        info.EnumerationItems.Select(i => i.ClrValue.ToString()).ShouldBe(["PkRatio", "PkUnitary", "PkPercent", "PkFraction", "PkIntegerFraction"]);
        info.EnumerationItems.Select(i => Convert.ToInt32(i.ClrValue, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe([0, 1, 2, 3, 4]);
    }

    [Fact]
    public void GivenViewStatusInRegistry_WhenRead_ThenItIsAnEnumerationWithStringRmValues()
    {
        var info = RmTypeRegistry.Get("VIEW_STATUS");

        info.IsEnumeration.ShouldBeTrue();
        info.ClrType.ShouldBe(typeof(ViewStatus));
        info.EnumerationItems.Select(i => $"{i.Name}={i.RmValue}:{i.RmValue.GetType().Name}:{i.ClrValue}").ShouldBe(
            ["active=active:String:Active", "inactive=inactive:String:Inactive"]);
    }

    [Theory]
    [InlineData("PROPORTION_KIND")]
    [InlineData("VIEW_STATUS")]
    public void GivenEnumeration_WhenCreate_ThenInvalidOperationExceptionNamesIt(string rmTypeName)
    {
        var exception = Should.Throw<InvalidOperationException>(() => RmTypeRegistry.Get(rmTypeName).Create());

        exception.Message.ShouldContain(rmTypeName);
        exception.Message.ShouldContain("enumeration");
    }

    [Fact]
    public void GivenClass_WhenRead_ThenItIsNotAnEnumeration()
    {
        var info = RmTypeRegistry.Get("DV_QUANTITY");

        info.IsEnumeration.ShouldBeFalse();
        info.EnumerationItems.ShouldBeEmpty();
    }

    [Fact]
    public void GivenDvProportion_WhenRead_ThenProportionKindIsAnAncestorByNameButNotTheClrBaseAndTypeStaysInt()
    {
        var info = RmTypeRegistry.Get("DV_PROPORTION");

        info.Ancestors.ShouldContain("PROPORTION_KIND");
        info.Conforms("PROPORTION_KIND").ShouldBeTrue();
        typeof(DvProportion).BaseType.ShouldBe(typeof(DvAmount));
        info.FindAttribute("type")!.ClrType.ShouldBe(typeof(int));
    }

    [Theory]
    [InlineData("VALIDITY_KIND")]
    [InlineData("VERSION_STATUS")]
    public void GivenBaseEnumerationUnreachableFromTheRm_WhenLookedUp_ThenItIsNotGenerated(string rmTypeName)
    {
        RmTypeRegistry.TryGet(rmTypeName, out _).ShouldBeFalse();
    }

    private static List<string> Members(Type enumType) =>
        [.. Enum.GetNames(enumType).Select(name => $"{name}={Convert.ToInt32(Enum.Parse(enumType, name), System.Globalization.CultureInfo.InvariantCulture)}")];
}
