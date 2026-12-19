// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Tests.Parsing;

public class FlatKeyExpressionVisitorTests
{
    [Theory]
    [InlineData("vital_signs/body_temperature:0/any_event:0/temperature|magnitude", 4)]
    [InlineData("vital_signs/body_temperature:0/any_event:0/temperature/_normal_range/lower|magnitude", 6)]
    [InlineData("ctx/participation_name:1", 1)]
    [InlineData("vital_signs", 1)]
    public void GivenParsedKey_WhenScannedBySegmentCounter_ThenEverySegmentIsCounted(string text, int expected) =>
        FlatKeyParser.Parse(text).Expression.ShouldNotBeNull().Accept(new SegmentCounter(), 1).ShouldBe(expected);

    [Fact]
    public void GivenWeightInContext_WhenScanned_ThenTheContextReachesEveryPart() =>
        FlatKeyParser.Parse("a/b/c|d").Expression.ShouldNotBeNull().Accept(new SegmentCounter(), 10).ShouldBe(30);

    [Fact]
    public void GivenCompositionKey_WhenWalkedByDefaultVisitor_ThenPartsAreVisitedInKeyOrder() =>
        FlatKeyParser.Parse("path/observation:0/_link:0|meaning|code").Expression.ShouldNotBeNull()
            .Accept(new PartRecorder(), "> ")
            .ShouldBe(["> path", "> observation:0", "> _link:0", "> |meaning", "> |code"]);

    [Fact]
    public void GivenContextKey_WhenWalkedByDefaultVisitor_ThenFieldThenSuffixesAreVisited() =>
        FlatKeyParser.Parse("ctx/participation_identifiers:0|id:1").Expression.ShouldNotBeNull()
            .Accept(new PartRecorder(), string.Empty)
            .ShouldBe(["participation_identifiers:0", "|id:1"]);

    [Fact]
    public void GivenIdentifierList_WhenWalkedByDefaultVisitor_ThenRowsAreVisitedInOrder() =>
        FlatIdentifierListParser.Parse("a::b::c::d;::::e::").List.ShouldNotBeNull()
            .Accept(new PartRecorder(), "#")
            .ShouldBe(["#a::b::c::d", "#::::e::"]);

    [Fact]
    public void GivenVisitorWithoutOverrides_WhenWalked_ThenSeedIsTheResult() =>
        FlatKeyParser.Parse("a/b|c").Expression.ShouldNotBeNull().Accept(new NothingVisitor(), 0).ShouldBeNull();

    [Theory]
    [InlineData("", false)]
    [InlineData("a b", false)]
    [InlineData("_a", false)]
    [InlineData("1a", false)]
    [InlineData("Link", true)]
    [InlineData("_link", true)]
    public void GivenInvalidSegmentName_WhenSegmentConstructed_ThenArgumentException(string name, bool isRmAttribute) =>
        Should.Throw<ArgumentException>(() => new FlatSegment(name, isRmAttribute, null, default, null)).ParamName.ShouldBe("name");

    [Fact]
    public void GivenIndexWithoutSpan_WhenSegmentConstructed_ThenArgumentException()
    {
        Should.Throw<ArgumentException>(() => new FlatSegment("a", false, 0, default, null)).ParamName.ShouldBe("indexSpan");
        Should.Throw<ArgumentException>(() => new FlatSuffix("a", null, default, new SdtSpan(0, 1))).ParamName.ShouldBe("indexSpan");
        Should.Throw<ArgumentOutOfRangeException>(() => new FlatSegment("a", false, -1, default, default(SdtSpan)));
    }

    [Fact]
    public void GivenIndexedOrAttributeRoot_WhenCompositionKeyConstructed_ThenArgumentException()
    {
        var indexed = new FlatSegment("a", false, 0, default, default(SdtSpan));
        var attribute = new FlatSegment("a", true, null, default, null);

        Should.Throw<ArgumentException>(() => new FlatCompositionKey(indexed, [], [], default)).ParamName.ShouldBe("root");
        Should.Throw<ArgumentException>(() => new FlatCompositionKey(attribute, [], [], default)).ParamName.ShouldBe("root");
        Should.Throw<ArgumentException>(() => new FlatCompositionKey(Segment("a"), default, [], default)).ParamName.ShouldBe("segments");
        Should.Throw<ArgumentException>(() => new FlatCompositionKey(Segment("a"), [null!], [], default)).ParamName.ShouldBe("segments");
    }

    [Fact]
    public void GivenFieldThatIsNotAWord_WhenContextKeyConstructed_ThenArgumentException() =>
        Should.Throw<ArgumentException>(() => new FlatContextKey(Segment("Language"), [], default)).ParamName.ShouldBe("field");

    [Theory]
    [InlineData("Magnitude")]
    [InlineData("_x")]
    [InlineData("")]
    public void GivenInvalidSuffixName_WhenSuffixConstructed_ThenArgumentException(string name) =>
        Should.Throw<ArgumentException>(() => new FlatSuffix(name, null, default, null)).ParamName.ShouldBe("name");

    [Fact]
    public void GivenInvalidComponents_WhenIdentifierNodesConstructed_ThenArgumentException()
    {
        Should.Throw<ArgumentException>(() => new FlatIdentifierRow(null, null, string.Empty, null, default)).ParamName.ShouldBe("id");
        Should.Throw<ArgumentException>(() => new FlatIdentifierRow("a:b", null, "id", null, default)).ParamName.ShouldBe("issuer");
        Should.Throw<ArgumentException>(() => new FlatIdentifierRow(null, null, "id", "t;u", default)).ParamName.ShouldBe("type");
        Should.Throw<ArgumentException>(() => new FlatIdentifierRow(null, "\uD800", "id", null, default)).ParamName.ShouldBe("assigner");
        Should.Throw<ArgumentException>(() => new FlatIdentifierList([], default)).ParamName.ShouldBe("rows");
    }

    private static FlatSegment Segment(string name) => new(name, false, null, default, null);

    private sealed class SegmentCounter : DefaultFlatKeyExpressionVisitor<int, int>
    {
        public override int VisitSegment(FlatSegment segment, int context) => context;

        protected override int Seed(int context) => 0;

        protected override int Combine(int aggregate, int part) => aggregate + part;
    }

    private sealed class PartRecorder : DefaultFlatKeyExpressionVisitor<string, ImmutableList<string>>
    {
        public override ImmutableList<string> VisitSegment(FlatSegment segment, string context) => [context + segment];

        public override ImmutableList<string> VisitSuffix(FlatSuffix suffix, string context) => [context + "|" + suffix];

        public override ImmutableList<string> VisitIdentifierRow(FlatIdentifierRow row, string context) => [context + row];

        protected override ImmutableList<string> Seed(string context) => [];

        protected override ImmutableList<string> Combine(ImmutableList<string> aggregate, ImmutableList<string> part) => aggregate.AddRange(part);
    }

    private sealed class NothingVisitor : DefaultFlatKeyExpressionVisitor<int, object?>;
}
