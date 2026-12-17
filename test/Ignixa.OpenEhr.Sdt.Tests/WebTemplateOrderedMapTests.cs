// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

public class WebTemplateOrderedMapTests
{
    private static WebTemplateOrderedMap<string> Map(params (string Key, string Value)[] pairs) =>
        new(pairs.Select(pair => KeyValuePair.Create(pair.Key, pair.Value)));

    [Fact]
    public void GivenPairs_WhenEnumerated_ThenKeysValuesAndPairsFollowTheSourceOrder()
    {
        var map = Map(("zz", "1"), ("aa", "2"), ("mm", "3"));

        map.Keys.ShouldBe(["zz", "aa", "mm"]);
        map.Values.ShouldBe(["1", "2", "3"]);
        map.Select(pair => pair.Key).ShouldBe(["zz", "aa", "mm"]);
        map.Count.ShouldBe(3);
    }

    [Fact]
    public void GivenMap_WhenLookedUp_ThenIndexerContainsKeyAndTryGetValueAgree()
    {
        var map = Map(("en", "Name"), ("de", "Name_de"));

        map["de"].ShouldBe("Name_de");
        map.ContainsKey("en").ShouldBeTrue();
        map.ContainsKey("EN").ShouldBeFalse();
        map.TryGetValue("en", out var value).ShouldBeTrue();
        value.ShouldBe("Name");
        map.TryGetValue("fr", out _).ShouldBeFalse();
        Should.Throw<KeyNotFoundException>(() => map["fr"]);
    }

    [Fact]
    public void GivenDuplicateKey_WhenCreated_ThenItIsRejected() =>
        Should.Throw<ArgumentException>(() => Map(("en", "a"), ("en", "b")));

    [Fact]
    public void GivenSourceChangedAfterCopy_WhenRead_ThenTheMapIsUnchanged()
    {
        var source = new List<KeyValuePair<string, string>> { new("en", "a") };
        var map = new WebTemplateOrderedMap<string>(source);

        source.Clear();

        map.Count.ShouldBe(1);
        map.ShouldNotBeAssignableTo<IDictionary<string, string>>();
    }
}
