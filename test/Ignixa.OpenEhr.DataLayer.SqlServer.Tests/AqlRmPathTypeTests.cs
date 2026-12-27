// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Typing a path against the RM keeps the generic arguments an attribute declares. A DV_INTERVAL of DV_DATE_TIME has
/// a DV_DATE_TIME bound, not a bound of any ordered type, so what only a quantity has is not an attribute of it.
/// </summary>
/// <remarks>
/// These tests drive <see cref="AqlRmPathType"/> directly. The one attribute that declares a DV_INTERVAL of
/// DV_DATE_TIME and is a single value, PARTICIPATION.time, sits behind a repeated attribute that no query can step
/// through without a predicate, and a PARTICIPATION has no archetype node id to put one on.
/// </remarks>
public sealed class AqlRmPathTypeTests
{
    [Theory]
    [InlineData("PARTICIPATION", "time/lower/value")]
    [InlineData("PARTICIPATION", "time/upper/value")]
    [InlineData("DV_QUANTITY", "normal_range/lower/magnitude")]
    [InlineData("DV_QUANTITY", "normal_range/lower/units")]
    [InlineData("DV_COUNT", "normal_range/upper/magnitude")]
    [InlineData("DV_PROPORTION", "normal_range/lower/numerator")]
    [InlineData("OBSERVATION", "data/events/time/value")]
    [InlineData("OBSERVATION", "data/origin/value")]
    [InlineData("OBSERVATION", "data/events/data/items/value/magnitude")]
    [InlineData("ELEMENT", "value/magnitude")]
    [InlineData("ELEMENT", "value/normal_range/lower/units")]
    public void GivenPathTheRmDeclares_WhenAdvancing_ThenItIsAccepted(string owner, string path) =>
        Should.NotThrow(() => Walk(owner, path));

    [Theory]
    [InlineData("PARTICIPATION", "time/lower/units", "units")]
    [InlineData("PARTICIPATION", "time/upper/magnitude", "magnitude")]
    [InlineData("PARTICIPATION", "time/lower/bogus", "bogus")]
    [InlineData("DV_QUANTITY", "normal_range/lower/symbol", "symbol")]
    [InlineData("DV_COUNT", "normal_range/lower/units", "units")]
    [InlineData("DV_PROPORTION", "normal_range/upper/units", "units")]
    public void GivenAttributeTheDeclaredGenericArgumentLacks_WhenAdvancing_ThenNamedNotSupported(string owner, string path, string named) =>
        Should.Throw<AqlNotSupportedException>(() => Walk(owner, path)).Message.ShouldContain(named);

    /// <summary>
    /// The one scalar a whole value sorts by. A DV_COUNT has none: the RM only offers one where other data types are allowed
    /// too, so no path is typed as exactly a DV_COUNT and a query sorts by its magnitude explicitly.
    /// </summary>
    [Theory]
    [InlineData("DV_DATE_TIME", "value")]
    [InlineData("DV_COUNT", null)]
    [InlineData("DV_QUANTITY", null)]
    [InlineData("DV_DATE", null)]
    [InlineData("DV_DURATION", null)]
    [InlineData("DV_TEXT", null)]
    [InlineData("EVENT_CONTEXT", null)]
    [InlineData("COMPOSITION", null)]
    public void GivenAnRmType_WhenOrderingItWhole_ThenOnlyAnInstantHasAnOrderScalar(string type, string? scalar) =>
        AqlRmPathType.Of(RmTypeRegistry.Get(type)).OrderScalar.ShouldBe(scalar);

    [Fact]
    public void GivenAValueOfSeveralTypes_WhenOrderingItWhole_ThenItHasNoOrderScalar() =>
        AqlRmPathType.Of(RmTypeRegistry.Get("ELEMENT")).Advance("value", predicated: false).Next.OrderScalar.ShouldBeNull();

    /// <summary>An attribute some types declare as a primitive and others as an object is known only by its stored value.</summary>
    [Theory]
    [InlineData("ELEMENT", "value/value", true)]
    [InlineData("ELEMENT", "value/accuracy", true)]
    [InlineData("ELEMENT", "value/lower/accuracy", true)]
    [InlineData("ELEMENT", "value/magnitude", false)]
    [InlineData("ELEMENT", "value", false)]
    [InlineData("DV_TEXT", "value", false)]
    [InlineData("DV_STATE", "value", false)]
    public void GivenAnAttribute_WhenItsOwnersDisagreeOnPrimitiveOrObject_ThenItIsAmbiguous(string owner, string path, bool ambiguous) =>
        Walk(owner, path).IsAmbiguous.ShouldBe(ambiguous);

    private static AqlRmPathType Walk(string owner, string path)
    {
        RmTypeRegistry.TryGet(owner, out RmTypeInfo? type).ShouldBeTrue();
        AqlRmPathType current = AqlRmPathType.Of(type!);
        foreach (string attribute in path.Split('/'))
        {
            current = current.Advance(attribute, predicated: false).Next;
        }

        return current;
    }
}
