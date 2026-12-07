// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>Guards that every registered RM type and closure can be written and read back.</summary>
public class OpenEhrJsonRegistryRoundTripTests
{
    public static TheoryData<string> ConcreteTypes() => [.. ConcreteTypeNames()];

    public static TheoryData<string> EnumerationTypes() =>
        [.. RmTypeRegistry.All.Where(t => t.IsEnumeration).Select(t => t.RmName)];

    [Fact]
    public void GivenTheRegistry_WhenConcreteTypesAreListed_ThenGenericClosuresAreIncluded()
    {
        var names = ConcreteTypeNames().ToList();

        names.ShouldContain("COMPOSITION");
        names.ShouldContain("DV_INTERVAL<DV_QUANTITY>");
        names.ShouldContain("HISTORY<ITEM_TREE>");
        names.ShouldContain("ORIGINAL_VERSION<COMPOSITION>");
    }

    [Theory]
    [MemberData(nameof(ConcreteTypes))]
    public void GivenMinimalInstanceOfEveryConcreteType_WhenRoundTripped_ThenTheJsonIsStableAndStartsWithTheGenericName(string rmName)
    {
        var info = RmTypeRegistry.Get(rmName);

        var json = OpenEhrJson.Serialize(info.Create());
        var read = OpenEhrJson.Deserialize(json, info.RmName);

        read.GetType().ShouldBe(info.ClrType);
        OpenEhrJson.Serialize(read).ShouldBe(json);
        using var document = JsonDocument.Parse(json);
        var first = document.RootElement.EnumerateObject().First();
        first.Name.ShouldBe("_type");
        first.Value.GetString().ShouldBe(info.RmGenericName);
    }

    [Theory]
    [MemberData(nameof(EnumerationTypes))]
    public void GivenEveryEnumerationItem_WhenRoundTripped_ThenTheSameMemberIsRead(string rmName)
    {
        var info = RmTypeRegistry.Get(rmName);

        foreach (var item in info.EnumerationItems)
        {
            var json = OpenEhrJson.Serialize(item.ClrValue);

            json.ShouldBe(item.RmValue is int value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"\"{item.RmValue}\"");
            OpenEhrJson.Deserialize(json, rmName).ShouldBe(item.ClrValue);
        }
    }

    private static IEnumerable<string> ConcreteTypeNames() =>
        RmTypeRegistry.All.Where(t => !t.IsAbstract && !t.IsEnumeration).Select(t => t.RmName);
}
