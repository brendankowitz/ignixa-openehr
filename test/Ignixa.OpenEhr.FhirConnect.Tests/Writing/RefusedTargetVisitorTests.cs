// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.FhirPath.Expressions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The defensive contract of <see cref="RefusedTargetVisitor"/>: only a tree that proves an ordinary target clears
/// withholding. Every node kind has a stated outcome, and one the visitor does not know proves nothing.
/// </summary>
public sealed class RefusedTargetVisitorTests
{
    private static readonly TargetProvenance Observation = new(TargetProvenanceKind.Resource, "Observation");
    private static readonly TargetProvenance Code = Observation.Step("code");
    private static readonly PropertyAccessExpression Ordinary = new(null, "code");

    /// <summary>Kinds that only pass their focus on: each keeps an ordinary focus and cannot launder an unproven one.</summary>
    public static TheoryData<string> CarryingKinds =>
        ["property", "child", "where", "ofType", "as", "indexer", "parenthesized"];

    public static TheoryData<string> UnprovenKinds =>
    [
        "scope", "function", "arity", "focusless", "variable", "binary", "unary", "constant", "temporal", "identifier", "quantity", "empty", "instance",
    ];

    [Theory]
    [InlineData("code")]
    [InlineData("code.text")]
    [InlineData("code.unknown")]
    [InlineData("unknown")]
    [InlineData("$this.code")]
    [InlineData("component[0].code")]
    [InlineData("(code).text")]
    [InlineData("value.ofType(Quantity).unit")]
    [InlineData("value.as(Quantity).unit")]
    [InlineData("identifier.where(system = 'a' and value = 'b').value")]
    [InlineData("code.meta")]
    public void GivenNavigationToAnOrdinaryElement_WhenClassifying_ThenItIsOrdinary(string path) =>
        RefusedTargetVisitor.IsOrdinary(path, Observation).ShouldBeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("$this")]
    [InlineData("meta")]
    [InlineData("meta.tag")]
    [InlineData("contained")]
    [InlineData("Observation.code")]
    [InlineData("code.first()")]
    [InlineData("code | category")]
    [InlineData("code = 'x'")]
    [InlineData("%resource.code")]
    [InlineData("'code'")]
    [InlineData("code.")]
    [InlineData("code.where(text = 'unterminated)")]
    [InlineData("code #")]
    public void GivenATargetThatIsNotProvenOrdinary_WhenClassifying_ThenItIsNotOrdinary(string path) =>
        RefusedTargetVisitor.IsOrdinary(path, Observation).ShouldBeFalse();

    [Fact]
    public void GivenReceivers_WhenClassifyingTheSamePath_ThenTheReceiversProvenanceDecides()
    {
        RefusedTargetVisitor.IsOrdinary("meta", Code).ShouldBeTrue("an ordinary element has no resource Meta below it");
        RefusedTargetVisitor.IsOrdinary(string.Empty, Code).ShouldBeTrue();
        RefusedTargetVisitor.IsOrdinary("text", default).ShouldBeFalse();
        RefusedTargetVisitor.IsOrdinary(string.Empty, default).ShouldBeFalse();
    }

    [Fact]
    public void GivenAnElementThatHoldsAResource_WhenSteppingIntoIt_ThenNothingBelowItIsProven()
    {
        var entry = new TargetProvenance(TargetProvenanceKind.Resource, "Bundle").Step("entry");

        entry.Kind.ShouldBe(TargetProvenanceKind.Ordinary);
        entry.Step("resource").ShouldBe(default);
        entry.Step("resource").Step("code").ShouldBe(default);
    }

    [Theory]
    [MemberData(nameof(CarryingKinds))]
    public void GivenAKindThatCarriesItsFocus_WhenTracing_ThenItsOutcomeIsTheFocusOutcome(string kind)
    {
        RefusedTargetVisitor.Trace(Carrying(kind, Ordinary), Observation).Kind.ShouldBe(TargetProvenanceKind.Ordinary);
        RefusedTargetVisitor.Trace(Carrying(kind, new VariableRefExpression("x")), Observation).ShouldBe(default);
        RefusedTargetVisitor.Trace(Carrying(kind, new UnknownExpression()), Observation).ShouldBe(default);
    }

    [Theory]
    [MemberData(nameof(UnprovenKinds))]
    public void GivenAKindThatIsNotNavigation_WhenTracing_ThenNothingIsProvenEvenFromAnOrdinaryReceiver(string kind) =>
        RefusedTargetVisitor.Trace(Unproven(kind), Code).ShouldBe(default);

    [Fact]
    public void GivenAKindTheVisitorDoesNotKnow_WhenTracing_ThenNothingIsProven()
    {
        RefusedTargetVisitor.Trace(new UnknownExpression(), Code).ShouldBe(default);
        RefusedTargetVisitor.Trace(new UnknownChildExpression(Ordinary, "text"), Observation).ShouldBe(default, "a subclass of a known kind is unknown too");
    }

    [Fact]
    public void GivenANodeWithAnEmptyName_WhenTracing_ThenNothingIsProvenFromAnyReceiver()
    {
        TargetProvenance[] receivers = [Observation, Code, default];
        Expression[] nodes = [new PropertyAccessExpression(null, ""), new PropertyAccessExpression(Ordinary, ""), new ChildExpression(Ordinary, "")];

        foreach (var receiver in receivers)
        {
            nodes.ShouldAllBe(node => RefusedTargetVisitor.Trace(node, receiver) == default);
        }
    }

    [Theory]
    [InlineData(@"c\u006fde")]
    [InlineData(@"\u0063ode")]
    [InlineData(@"unknown\`name")]
    [InlineData(@"unknown\\")]
    public void GivenANameThatStillHoldsAnEscape_WhenTracing_ThenNothingIsProvenFromARootOrAnOrdinaryReceiver(string name) =>
        TraceNamed(name).ShouldAllBe(provenance => provenance == default);

    [Theory]
    [InlineData("code")]
    [InlineData("unknown-name")]
    [InlineData("unknown name")]
    [InlineData("unknown.name")]
    [InlineData("unknown/name")]
    [InlineData("unknown'name")]
    public void GivenANameWithoutAnEscape_WhenTracing_ThenItIsOrdinaryFromARootOrAnOrdinaryReceiver(string name) =>
        TraceNamed(name).ShouldAllBe(provenance => provenance.Kind == TargetProvenanceKind.Ordinary);

    [Fact]
    public void GivenAPathAtTheLengthBound_WhenClassifying_ThenOnlyThePathWithinItIsProven()
    {
        var longest = new string('x', RefusedTargetVisitor.MaxLength);

        RefusedTargetVisitor.IsOrdinary(longest, Observation).ShouldBeTrue();
        RefusedTargetVisitor.IsOrdinary(longest + "x", Observation).ShouldBeFalse();
    }

    [Fact]
    public void GivenAPathAtEachBound_WhenClassifying_ThenOnlyThePathWithinBoundsIsProven()
    {
        var dots = (RefusedTargetVisitor.MaxTokens - 1) / 2;
        var longest = "code" + string.Concat(Enumerable.Repeat(".x", dots));
        var deepest = Nested(RefusedTargetVisitor.MaxOpenBrackets);

        // Both bounds at once: each level spends its share of the tokens on a chain before opening the next bracket.
        const int LevelTokens = RefusedTargetVisitor.MaxTokens / RefusedTargetVisitor.MaxOpenBrackets;
        var chain = string.Concat(Enumerable.Repeat(".x", (LevelTokens - 5) / 2));
        var combined = "code" + string.Concat(Enumerable.Repeat(chain + ".where(x", RefusedTargetVisitor.MaxOpenBrackets))
            + new string(')', RefusedTargetVisitor.MaxOpenBrackets);
        RefusedTargetVisitor.IsOrdinary(longest, Observation).ShouldBeTrue();
        RefusedTargetVisitor.IsOrdinary(longest + ".x", Observation).ShouldBeFalse();
        RefusedTargetVisitor.IsOrdinary(deepest, Observation).ShouldBeTrue();
        RefusedTargetVisitor.IsOrdinary(combined, Observation).ShouldBeTrue();
        RefusedTargetVisitor.IsOrdinary(Nested(RefusedTargetVisitor.MaxOpenBrackets + 1), Observation).ShouldBeFalse();

        static string Nested(int depth) => new string('(', depth) + "code" + new string(')', depth);
    }

    [Fact]
    public void GivenThreeAndFourOpenBrackets_WhenClassifying_ThenOnlyThreeAreAllowed()
    {
        RefusedTargetVisitor.IsOrdinary("(((code)))", Observation).ShouldBeTrue();
        RefusedTargetVisitor.IsOrdinary("((((code))))", Observation).ShouldBeFalse();
    }

    [Fact]
    public void GivenAnOrdinaryPath_WhenTheStackCheckFails_ThenThePathIsNotProven()
    {
        RefusedTargetVisitor.IsOrdinary("code", Observation, static () => true).ShouldBeTrue();
        RefusedTargetVisitor.IsOrdinary("code", Observation, static () => false).ShouldBeFalse();
    }

    // Both node kinds that name an element, each stepping directly from a resource root and from an ordinary element.
    private static TargetProvenance[] TraceNamed(string name)
    {
        Expression[] nodes = [new PropertyAccessExpression(null, name), new ChildExpression(new ScopeExpression("this"), name)];
        return [.. nodes.SelectMany(node => new[] { Observation, Code }.Select(receiver => RefusedTargetVisitor.Trace(node, receiver)))];
    }

    private static Expression Carrying(string kind, Expression focus) => kind switch
    {
        "property" => new PropertyAccessExpression(focus, "text"),
        "child" => new ChildExpression(focus, "text"),
        "where" or "ofType" or "as" => new FunctionCallExpression(focus, kind, [new ConstantExpression(true)]),
        "indexer" => new IndexerExpression(focus, new ConstantExpression(0)),
        "parenthesized" => new ParenthesizedExpression(focus),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static Expression Unproven(string kind) => kind switch
    {
        "scope" => new ScopeExpression("total"),
        "function" => new FunctionCallExpression(Ordinary, "first", []),
        "arity" => new FunctionCallExpression(Ordinary, "where", []),
        "focusless" => new FunctionCallExpression(null, "where", [new ConstantExpression(true)]),
        "variable" => new VariableRefExpression("x"),
        "binary" => new BinaryExpression("|", Ordinary, Ordinary),
        "unary" => new UnaryExpression("-", Ordinary),
        "constant" => new ConstantExpression("code"),
        "temporal" => new TemporalConstantExpression("2024"),
        "identifier" => new IdentifierExpression("code"),
        "quantity" => new QuantityExpression(1m, "mg"),
        "empty" => new EmptyExpression(),
        "instance" => new InstanceSelectorExpression("Coding", []),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
