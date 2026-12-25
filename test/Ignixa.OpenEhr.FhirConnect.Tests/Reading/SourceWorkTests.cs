// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The work a read does inside the FHIRPath evaluator, where no expression node is evaluated, is still charged to the
/// call's work budget (design §3): every child the evaluator visits is charged before it gets it, so a comparison of
/// complex operands is metered like navigation. The source view indexes each element's children once.
/// </summary>
public class SourceWorkTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(64 * 1024, false)]
    public void GivenCachedStringsOnARepeatedTarget_WhenCompared_ThenTheirLengthCountsOnEveryVisit(int length, bool fits)
    {
        var text = new string('x', length);
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"target","component":[{"code":{"text":"{{{{text}}}}"},"valueString":"{{{{text}}}}"}]}},
              {"resource":{"resourceType":"Observation","id":"origin","focus":[
                {"reference":"Observation/target"},{"reference":"Observation/target"},
                {"reference":"Observation/target"},{"reference":"Observation/target"}]}}]}
            """);
        var target = source.Entries[0].Element;
        var origin = source.Entries[1].Element;
        source.Select("component.value", target).Values().ShouldBe([text]);
        source.Select("component.code.text", target).Values().ShouldBe([text]);

        // The four short comparisons fit in the remaining budget; the same visits to the cached long strings do not.
        source.Work.TrySpend(SourceLimits.MaxWork - 320).ShouldBeTrue();

        const string Expression = "focus.resolve().component.where(value = code.text)";
        var matches = source.TrySelect(Expression, origin);
        if (fits)
        {
            matches.ShouldNotBeNull().Count.ShouldBe(4);
            source.Issues.ShouldBeEmpty();
        }
        else
        {
            matches.ShouldBeNull();
            source.TrySelect("id", origin).ShouldBeNull();
            source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, Expression)]);
            source.Fidelity.ShouldBe(Fidelity.Unmapped);
        }
    }

    [Fact]
    public void GivenAnEqualityOfLargeComplexOperands_WhenEvaluatedRepeatedly_ThenTheComparisonIsChargedToTheWorkBudget()
    {
        // Each comparison visits the Patient, its name and the 60,000 given names on both sides: about 120,000 steps.
        var source = SourceFixture.Read(GivenNames(60_000));
        const string Expression = "entry.where(resource = resource)";

        var first = source.TrySelect(Expression, source.Root);
        _ = source.TrySelect(Expression, source.Root);
        var third = source.TrySelect(Expression, source.Root);

        first.ShouldNotBeNull().ShouldHaveSingleItem();
        third.ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, Expression)]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAWideElementReadFirstWhenLittleBudgetIsLeft_WhenItIsRefused_ThenItsChildrenWereNotMaterialized()
    {
        var source = SourceFixture.Read(GivenNames(60_000));
        var patient = source.Entries[0].Element;
        source.Work.TrySpend(SourceLimits.MaxWork - 10_000).ShouldBeTrue();

        var start = GC.GetAllocatedBytesForCurrentThread();
        var given = source.TrySelect("name.given", patient);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        given.ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "name.given")]);
        bytes.ShouldBeLessThan(2L * 1024 * 1024);
    }

    [Fact]
    public void GivenAReadOfManyMoreThanTheMatchCap_WhenEvaluated_ThenOnlyOnePastTheCapIsCollected()
    {
        const int GivenCount = 60_000;
        var source = SourceFixture.Read(GivenNames(GivenCount));
        var patient = source.Entries[0].Element;
        var name = patient.Element.Children("name").ShouldHaveSingleItem();
        var givenNames = name.Children("given");
        givenNames.Count.ShouldBe(GivenCount);
        var collected = 0;
        IElement[] observed = [.. givenNames.Select(element => new MatchProbe(element, () => collected++))];
        var focus = patient with { Element = new MatchProbe(name, given: observed) };

        var given = source.TrySelect("given", focus);

        given.ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.MappingLimit, "given")]);
        collected.ShouldBe(SourceLimits.MaxMatches + 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAChoiceBesideManySiblings_WhenRead_ThenTheSiblingsAreNotEnumerated(bool present)
    {
        // Ignixa's choice fallback would walk every component to look for valueXxx.
        var components = string.Join(",", Enumerable.Repeat("""{"code":{"text":"c"}}""", 20_000));
        var choice = present ? "\"valueString\":\"x\"," : string.Empty;
        var source = SourceFixture.Read($$"""{"resourceType":"Observation","status":"final",{{choice}}"component":[{{components}}]}""");
        var observation = source.Entries[0].Element;
        _ = source.TrySelect("status", observation);

        var start = GC.GetAllocatedBytesForCurrentThread();
        var value = source.TrySelect("value", observation);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        value.ShouldNotBeNull().Values().ShouldBe(present ? ["x"] : []);
        bytes.ShouldBeLessThan(256L * 1024);
    }

    [Fact]
    public void GivenAPresentChoice_WhenReadByItsName_ThenItIsStillSelected()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","valueQuantity":{"value":1},"_status":{"id":"s"}}""");
        var observation = source.Entries[0].Element;

        source.Select("value.ofType(Quantity).value", observation).Values().ShouldBe(["1"]);
        source.Select("status.id", observation).Values().ShouldBe(["s"]);
    }

    [Fact]
    public void GivenABundleOfTenTwentyFourEntries_WhenRead_ThenEachEntryIsFoundWithoutRewrappingTheEntryList()
    {
        var json = SourceFixture.Parse(Bundle(1_024));
        _ = SourceFixture.Read(Bundle(2)); // Warm up outside the measured interval.

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = SourceFixture.Read(json);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        source.Entries.Count.ShouldBe(1_024);
        source.Entries[1_023].Element.Element.Location.ShouldBe("Bundle.entry[1023].resource");
        bytes.ShouldBeLessThan(32L * 1024 * 1024);
    }

    private static string GivenNames(int count) =>
        """{"resourceType":"Patient","name":[{"given":[""" + string.Join(",", Enumerable.Repeat("\"a\"", count)) + "]}]}";

    private static string Bundle(int entries) =>
        """{"resourceType":"Bundle","type":"collection","entry":["""
        + string.Join(",", Enumerable.Range(0, entries).Select(_ => """{"resource":{"resourceType":"Observation","status":"final"}}""")) + "]}";

    // The collector looks up the owner by location as it turns each evaluated result into a source match.
    private sealed class MatchProbe(IElement element, Action? onLocationRead = null, IReadOnlyList<IElement>? given = null) : IElement
    {
        public string Name => element.Name;
        public object? Value => element.Value;
        public string InstanceType => element.InstanceType;
        public IType? Type => element.Type;
        public bool HasPrimitiveValue => element.HasPrimitiveValue;

        public string Location
        {
            get
            {
                onLocationRead?.Invoke();
                return element.Location;
            }
        }

        public IReadOnlyList<IElement> Children(string? name = null) =>
            name == "given" && given is not null ? given : element.Children(name);

        public T? Meta<T>() where T : class => element.Meta<T>();
    }
}
