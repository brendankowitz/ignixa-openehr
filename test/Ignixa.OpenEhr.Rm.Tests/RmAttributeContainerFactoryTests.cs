// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary><see cref="RmAttributeInfo.CreateContainer"/>: the reflection-free factory for List, Set and Hash attribute values.</summary>
public class RmAttributeContainerFactoryTests
{
    [Theory]
    [InlineData("CLUSTER", "items", typeof(List<Item>))]
    [InlineData("RESOURCE_DESCRIPTION", "other_contributors", typeof(List<string>))]
    [InlineData("RESOURCE_DESCRIPTION", "details", typeof(Dictionary<string, ResourceDescriptionItem>))]
    [InlineData("DV_QUANTITY", "other_reference_ranges", typeof(List<ReferenceRange<DvOrdered>>))]
    [InlineData("HISTORY<ITEM_TREE>", "events", typeof(List<Event<ItemTree>>))]
    public void GivenContainerAttribute_WhenContainerCreated_ThenItIsAnEmptyInstanceOfThePropertyType(string owner, string attributeName, Type expected)
    {
        var attribute = RmTypeRegistry.Get(owner).FindAttribute(attributeName)!;

        var container = attribute.CreateContainer();

        container.GetType().ShouldBe(expected);
        ((ICollection)container).Count.ShouldBe(0);
    }

    [Fact]
    public void GivenContainerAttribute_WhenContainerCreatedTwice_ThenEachCallReturnsAFreshInstance()
    {
        var attribute = RmTypeRegistry.Get("CLUSTER").FindAttribute("items")!;

        var first = (IList)attribute.CreateContainer();
        first.Add(new Element());
        var second = attribute.CreateContainer();

        second.ShouldNotBeSameAs(first);
        ((IList)second).Count.ShouldBe(0);
    }

    [Fact]
    public void GivenCreatedContainer_WhenFilledAndSet_ThenTheOwnerHoldsIt()
    {
        var owner = RmTypeRegistry.Get("RESOURCE_DESCRIPTION");
        var attribute = owner.FindAttribute("details")!;
        var instance = owner.Create();

        var details = (IDictionary)attribute.CreateContainer();
        details.Add("en", new ResourceDescriptionItem { Purpose = "p" });
        attribute.Set(instance, details);

        ((ResourceDescription)instance).Details!["en"].Purpose.ShouldBe("p");
    }

    [Theory]
    [InlineData("DV_TEXT", "value")]
    [InlineData("ELEMENT", "value")]
    [InlineData("DV_MULTIMEDIA", "data")]
    [InlineData("DV_MULTIMEDIA", "integrity_check")]
    public void GivenSingleValuedOrOctetArrayAttribute_WhenContainerCreated_ThenInvalidOperationExceptionIsThrown(string owner, string attributeName)
    {
        var attribute = RmTypeRegistry.Get(owner).FindAttribute(attributeName)!;

        Should.Throw<InvalidOperationException>(() => attribute.CreateContainer()).Message.ShouldContain($"'{attributeName}'");
    }

    [Fact]
    public void GivenEveryRegisteredAttribute_WhenContainerCreated_ThenExactlyListSetAndHashAttributesYieldAnEmptyPropertyInstance()
    {
        var attributes = RmTypeRegistry.All.SelectMany(t => t.Attributes).ToList();
        var containers = attributes.Where(a => a.IsContainer && a.ClrType != typeof(byte[])).ToList();

        containers.Count.ShouldBeGreaterThan(0);
        foreach (var attribute in containers)
        {
            var container = attribute.CreateContainer();
            container.GetType().ShouldBe(attribute.ClrType, attribute.ToString());
            ((ICollection)container).Count.ShouldBe(0, attribute.ToString());
        }

        foreach (var attribute in attributes.Except(containers))
        {
            Should.Throw<InvalidOperationException>(() => attribute.CreateContainer(), attribute.ToString());
        }
    }
}
