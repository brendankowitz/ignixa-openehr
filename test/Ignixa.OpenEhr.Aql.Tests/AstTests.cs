// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

public class AstTests
{
    private static readonly AqlPosition At = new AqlPosition(1, 1);

    [Fact]
    public void GivenEhrRootWithoutPredicate_WhenImplicitEhrIdIsBound_ThenNewQueryCarriesImplicitPredicateAndOriginalIsUnchanged()
    {
        AqlQuery parsed = Aql.Parse("SELECT c FROM EHR e CONTAINS COMPOSITION c");

        AqlQuery bound = parsed.WithFrom(parsed.From.WithEhrId(AqlEhrIdPredicate.Implicit(new AqlParameter("ehrId", AqlPosition.None))));

        AqlEhrIdPredicate ehrId = bound.From.EhrId.ShouldNotBeNull();
        ehrId.IsImplicit.ShouldBeTrue();
        ehrId.Path.ToString().ShouldBe("ehr_id/value");
        ehrId.Position.ShouldBe(AqlPosition.None);
        bound.From.ToString().ShouldBe("EHR e[ehr_id/value=$ehrId] CONTAINS COMPOSITION c");
        bound.Select.ShouldBeSameAs(parsed.Select);
        parsed.From.EhrId.ShouldBeNull();
    }

    [Fact]
    public void GivenNonEhrRoot_WhenWrappedInImplicitEhr_ThenRootBecomesEhrContainingOriginalRoot()
    {
        AqlQuery parsed = Aql.Parse("SELECT c FROM COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]");
        AqlEhrIdPredicate ehrId = AqlEhrIdPredicate.Implicit(new AqlStringLiteral("7d44b88c-4199-4bad-97dc-d78268e01398", AqlPosition.None));

        AqlQuery bound = parsed.WithFrom(new AqlClassExpression("EHR", null, null, ehrId, parsed.From, AqlPosition.None));

        bound.From.ToString().ShouldBe(
            "EHR[ehr_id/value='7d44b88c-4199-4bad-97dc-d78268e01398'] CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]");
        bound.From.Contains.ShouldBeSameAs(parsed.From);
    }

    [Fact]
    public void GivenExplicitEhrIdPredicate_WhenParsed_ThenItIsDistinguishableFromImplicit()
    {
        AqlEhrIdPredicate ehrId = Aql.Parse("SELECT e FROM EHR e[ehr_id/value=$id]").From.EhrId.ShouldNotBeNull();

        ehrId.IsImplicit.ShouldBeFalse();
        ehrId.Position.ShouldNotBe(AqlPosition.None);
    }

    [Fact]
    public void GivenNodeIdBesideOtherOperatorOrLongerPathComparison_WhenPredicateCreated_ThenItIsAccepted()
    {
        AqlPredicate predicate = new AqlPredicate(
            new AqlNodeId("at0001", At),
            null,
            [
                NodeIdComparison(new AqlStringLiteral("x", At), AqlComparisonOperator.NotEqual),
                NodeIdComparison(new AqlIntegerLiteral(5, At), AqlComparisonOperator.GreaterThan),
                new AqlPredicateComparison(PlainPath("name", "archetype_node_id"), AqlComparisonOperator.Equal, new AqlStringLiteral("y", At), At),
            ],
            At);

        predicate.ToString().ShouldBe("[at0001 and archetype_node_id!='x' and archetype_node_id>5 and name/archetype_node_id='y']");
    }

    [Fact]
    public void GivenSingleNumericNodeIdEquality_WhenPredicateCreated_ThenItIsAcceptedAndRenderedUnchanged()
    {
        AqlPredicate predicate = new AqlPredicate(null, null, [NodeIdComparison(new AqlIntegerLiteral(5, At))], At);

        predicate.ToString().ShouldBe("[archetype_node_id=5]");
    }

    [Fact]
    public void GivenImplicitEhrIdWithNonStringValue_WhenCreated_ThenArgumentExceptionIsThrown()
    {
        Should.Throw<ArgumentException>(() => AqlEhrIdPredicate.Implicit(new AqlIntegerLiteral(5, At)));
    }

    [Fact]
    public void GivenPublishedThreeArgumentAqlColumnConstructor_WhenLookedUpAndInvoked_ThenItStillExistsAndLeavesAliasPositionNone()
    {
        // Callers compiled against the original constructor bind to its exact signature, so an optional parameter on a
        // longer one is not a substitute: source compiles, but the old binary fails with MissingMethodException.
        System.Reflection.ConstructorInfo? published = typeof(AqlColumn).GetConstructor([typeof(IAqlColumnExpression), typeof(string), typeof(AqlPosition)]);

        published.ShouldNotBeNull();
        published.IsPublic.ShouldBeTrue();
        AqlColumn column = (AqlColumn)published.Invoke([Path(), "alias", At]);
        column.Alias.ShouldBe("alias");
        column.Position.ShouldBe(At);
        column.AliasPosition.ShouldBe(AqlPosition.None);
    }

    [Fact]
    public void GivenEhrIdPredicateWithOtherPath_WhenCreated_ThenArgumentExceptionIsThrown()
    {
        AqlPath path = new AqlPath([new AqlPathSegment("system_id", null, At), new AqlPathSegment("value", null, At)], At);

        Should.Throw<ArgumentException>(() => new AqlEhrIdPredicate(path, new AqlParameter("id", At), At));
    }

    public static TheoryData<string, Func<AqlPath>> NonEhrIdPaths => new TheoryData<string, Func<AqlPath>>
    {
        { "first segment only", () => PlainPath("ehr_id") },
        { "second segment only", () => PlainPath("value") },
        { "extra trailing segment", () => PlainPath("ehr_id", "value", "x") },
        { "reversed", () => PlainPath("value", "ehr_id") },
        { "upper case first segment", () => PlainPath("EHR_ID", "value") },
        { "upper case second segment", () => PlainPath("ehr_id", "VALUE") },
        { "predicate on first segment", () => new AqlPath([new AqlPathSegment("ehr_id", NodePredicate(), At), new AqlPathSegment("value", null, At)], At) },
        { "predicate on second segment", () => new AqlPath([new AqlPathSegment("ehr_id", null, At), new AqlPathSegment("value", NodePredicate(), At)], At) },
    };

    [Theory]
    [MemberData(nameof(NonEhrIdPaths))]
    public void GivenEhrIdPredicateWithPathThatIsNotExactlyEhrIdValue_WhenCreated_ThenArgumentExceptionIsThrown(string scenario, Func<AqlPath> path)
    {
        Should.Throw<ArgumentException>(() => new AqlEhrIdPredicate(path(), new AqlParameter("id", At), At), scenario);
    }

    [Fact]
    public void GivenEhrIdValuePathWithoutPredicates_WhenCreated_ThenPredicateIsAccepted()
    {
        AqlEhrIdPredicate predicate = new AqlEhrIdPredicate(PlainPath("ehr_id", "value"), new AqlParameter("id", At), At);

        predicate.IsImplicit.ShouldBeFalse();
        predicate.ToString().ShouldBe("[ehr_id/value=$id]");
    }

    public static TheoryData<string, Func<object>> InvalidConstructions => new TheoryData<string, Func<object>>
    {
        { "EHR id on non-EHR class", () => new AqlClassExpression("COMPOSITION", "c", null, AqlEhrIdPredicate.Implicit(Parameter()), null, At) },
        { "archetype id on EHR", () => new AqlClassExpression("EHR", "e", Parameter(), null, null, At) },
        { "at-code as class archetype id", () => new AqlClassExpression("OBSERVATION", "o", new AqlNodeId("at0001", At), null, null, At) },
        { "reserved word as variable", () => new AqlClassExpression("COMPOSITION", "where", null, null, null, At) },
        { "non-identifier RM type", () => new AqlClassExpression("1COMPOSITION", "c", null, null, null, At) },
        { "single AND operand", () => new AqlAnd([Comparison()], At) },
        { "null OR operand", () => new AqlOr([Comparison(), null!], At) },
        { "single containment AND operand", () => new AqlContainmentAnd([new AqlClassExpression("OBSERVATION", "o", null, null, null, At)], At) },
        { "name without node id", () => new AqlPredicate(null, new AqlStringLiteral("x", At), [], At) },
        { "empty predicate", () => new AqlPredicate(null, null, [], At) },
        { "node id and quoted node id comparison", () => new AqlPredicate(new AqlNodeId("at0001", At), null, [NodeIdComparison(new AqlStringLiteral("at0002", At))], At) },
        { "node id and parameter node id comparison", () => new AqlPredicate(new AqlNodeId("at0001", At), null, [NodeIdComparison(Parameter())], At) },
        { "two node id comparisons", () => new AqlPredicate(null, null, [NodeIdComparison(Parameter()), NodeIdComparison(new AqlStringLiteral("at0002", At))], At) },
        { "null predicate comparison", () => new AqlPredicate(null, null, [null!], At) },
        { "null predicate comparison beside valid", () => new AqlPredicate(new AqlNodeId("at0001", At), null, [NodeIdComparison(new AqlStringLiteral("x", At), AqlComparisonOperator.NotEqual), null!], At) },
        { "node id and integer node id comparison", () => new AqlPredicate(new AqlNodeId("at0001", At), null, [NodeIdComparison(new AqlIntegerLiteral(5, At))], At) },
        { "node id and boolean node id comparison", () => new AqlPredicate(new AqlNodeId("at0001", At), null, [NodeIdComparison(new AqlBooleanLiteral(true, At))], At) },
        { "two numeric node id comparisons", () => new AqlPredicate(null, null, [NodeIdComparison(new AqlIntegerLiteral(5, At)), NodeIdComparison(new AqlIntegerLiteral(6, At))], At) },
        { "string and boolean node id comparisons", () => new AqlPredicate(null, null, [NodeIdComparison(new AqlStringLiteral("at0002", At)), NodeIdComparison(new AqlBooleanLiteral(false, At))], At) },
        { "MIN without argument", () => new AqlAggregate(AqlAggregateFunction.Min, null, false, At) },
        { "MAX DISTINCT", () => new AqlAggregate(AqlAggregateFunction.Max, Path(), true, At) },
        { "COUNT DISTINCT *", () => new AqlAggregate(AqlAggregateFunction.Count, null, true, At) },
        { "reserved alias", () => new AqlColumn(Path(), "order", At) },
        { "alias position without alias", () => new AqlColumn(Path(), null, At, new AqlPosition(1, 20)) },
        { "empty select", () => new AqlSelect(false, [], At) },
        { "empty path", () => new AqlPath([], At) },
        { "null path segment", () => new AqlPath([new AqlPathSegment("value", null, At), null!], At) },
        { "invalid node id", () => new AqlNodeId("name", At) },
        { "invalid parameter name", () => new AqlParameter("ehr-id", At) },
        { "non-string LIKE pattern", () => new AqlLike(Path(), new AqlIntegerLiteral(1, At), At) },
        { "empty MATCHES list", () => new AqlMatches(Path(), [], At) },
        { "OFFSET without LIMIT", () => Query(limit: null, offset: 0) },
        { "LIMIT zero", () => Query(limit: 0, offset: null) },
        { "undefined operator", () => new AqlComparison(Path(), (AqlComparisonOperator)99, Parameter(), At) },
        { "undefined function", () => new AqlFunctionCall((AqlFunction)99, [], At) },
        { "LENGTH without argument", () => new AqlFunctionCall(AqlFunction.Length, [], At) },
        { "MOD with one argument", () => new AqlFunctionCall(AqlFunction.Mod, [Path()], At) },
        { "SUBSTRING with four arguments", () => new AqlFunctionCall(AqlFunction.Substring, [Path(), Parameter(), Parameter(), Parameter()], At) },
        { "NOW with an argument", () => new AqlFunctionCall(AqlFunction.Now, [Parameter()], At) },
        { "CONCAT_WS with one argument", () => new AqlFunctionCall(AqlFunction.ConcatWs, [Parameter()], At) },
        { "TERMINOLOGY with a path argument", () => new AqlFunctionCall(AqlFunction.Terminology, [Path(), Parameter(), Parameter()], At) },
        { "TERMINOLOGY with an integer argument", () => new AqlFunctionCall(AqlFunction.Terminology, [new AqlIntegerLiteral(1, At), Parameter(), Parameter()], At) },
        { "null function argument", () => new AqlFunctionCall(AqlFunction.Abs, [null!], At) },
        { "node id function argument", () => new AqlFunctionCall(AqlFunction.Abs, [new AqlNodeId("at0001", At)], At) },
        { "default function arguments", () => new AqlFunctionCall(AqlFunction.Now, default, At) },
        { "function comparison without a function", () => new AqlFunctionComparison(Path(), AqlComparisonOperator.Equal, Parameter(), At) },
        { "function comparison with a literal left", () => new AqlFunctionComparison(Parameter(), AqlComparisonOperator.Equal, Now(), At) },
        { "function comparison with undefined operator", () => new AqlFunctionComparison(Now(), (AqlComparisonOperator)99, Parameter(), At) },
        { "empty MATCHES URI", () => new AqlMatchesUri(Path(), string.Empty, At) },
        { "MATCHES URI without scheme", () => new AqlMatchesUri(Path(), "snomed", At) },
        { "MATCHES URI with whitespace", () => new AqlMatchesUri(Path(), "http://a b", At) },
        { "MATCHES URI with closing brace", () => new AqlMatchesUri(Path(), "http://a}", At) },
        { "MATCHES TERMINOLOGY without a call", () => new AqlMatchesTerminology(Path(), [Parameter()], At) },
        { "MATCHES TERMINOLOGY with a non-terminology call", () => new AqlMatchesTerminology(Path(), [Now()], At) },
        { "MATCHES TERMINOLOGY with a path value", () => new AqlMatchesTerminology(Path(), [Terminology(), Path()], At) },
    };

    [Theory]
    [MemberData(nameof(InvalidConstructions))]
    public void GivenInvalidNode_WhenConstructed_ThenArgumentExceptionIsThrown(string scenario, Func<object> construct)
    {
        Should.Throw<ArgumentException>(construct, scenario);
    }

    [Fact]
    public void GivenNullPredicateComparison_WhenConstructed_ThenArgumentExceptionNamesComparisons()
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new AqlPredicate(null, null, [null!], At));

        exception.ParamName.ShouldBe("comparisons");
    }

    [Fact]
    public void GivenParseResultWithBothOrNeither_WhenConstructed_ThenArgumentExceptionIsThrown()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM COMPOSITION c");
        AqlIssue issue = new AqlIssue(AqlIssueKind.Syntax, "x", At);

        Should.Throw<ArgumentException>(() => new AqlParseResult(query, [issue]));
        Should.Throw<ArgumentException>(() => new AqlParseResult(null, []));
        Should.Throw<ArgumentException>(() => new AqlParseResult(query, default));
        new AqlParseResult(query, []).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData("EHR e CONTAINS (COMPOSITION c CONTAINS OBSERVATION o) AND EVALUATION v", "e{and(c{o},v)}")]
    [InlineData("EHR e CONTAINS (COMPOSITION c CONTAINS (OBSERVATION o OR OBSERVATION p)) AND EVALUATION v", "e{and(c{or(o,p)},v)}")]
    [InlineData("EHR e CONTAINS (COMPOSITION c CONTAINS OBSERVATION o) OR COMPOSITION d CONTAINS EVALUATION v", "e{or(c{o},d{v})}")]
    [InlineData("EHR e CONTAINS ((COMPOSITION c CONTAINS OBSERVATION o) AND EVALUATION v) OR INSTRUCTION i", "e{or(and(c{o},v),i)}")]
    [InlineData("EHR e CONTAINS EVALUATION v AND COMPOSITION c CONTAINS OBSERVATION o", "e{and(v,c{o})}")]
    [InlineData("EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o AND EVALUATION v", "e{c{and(o,v)}}")]
    [InlineData("EHR e CONTAINS COMPOSITION c CONTAINS SECTION s CONTAINS OBSERVATION o", "e{c{s{o}}}")]
    [InlineData("EHR e CONTAINS OBSERVATION o AND (OBSERVATION p AND EVALUATION v)", "e{and(o,and(p,v))}")]
    [InlineData("EHR e CONTAINS (OBSERVATION o OR OBSERVATION p) OR EVALUATION v", "e{or(or(o,p),v)}")]
    [InlineData("EHR e CONTAINS (OBSERVATION o OR OBSERVATION p) AND EVALUATION v", "e{and(or(o,p),v)}")]
    [InlineData("EHR e CONTAINS EVALUATION v OR OBSERVATION o AND COMPOSITION c CONTAINS OBSERVATION p", "e{or(v,and(o,c{p}))}")]
    [InlineData("EHR e CONTAINS (OBSERVATION o AND (COMPOSITION c CONTAINS OBSERVATION p)) OR EVALUATION v", "e{or(and(o,c{p}),v)}")]
    [InlineData("EHR e CONTAINS (COMPOSITION c CONTAINS OBSERVATION o AND EVALUATION v) OR INSTRUCTION i", "e{or(c{and(o,v)},i)}")]
    public void GivenContainment_WhenRenderedAndReparsed_ThenChildAndSiblingStructureIsPreserved(string from, string shape)
    {
        AqlQuery parsed = Aql.Parse("SELECT e FROM " + from);
        Shape(parsed.From).ShouldBe(shape);
        string rendered = parsed.From.ToString();

        AqlQuery reparsed = Aql.Parse("SELECT e FROM " + rendered);

        Shape(reparsed.From).ShouldBe(shape, rendered);
        reparsed.From.ToString().ShouldBe(rendered);
    }

    [Theory]
    [InlineData("EHR e CONTAINS COMPOSITION d AND COMPOSITION c CONTAINS OBSERVATION o", "EHR e CONTAINS COMPOSITION d AND COMPOSITION c CONTAINS OBSERVATION o")]
    [InlineData("EHR e CONTAINS (COMPOSITION d OR COMPOSITION c CONTAINS OBSERVATION o)", "EHR e CONTAINS COMPOSITION d OR COMPOSITION c CONTAINS OBSERVATION o")]
    [InlineData("EHR e CONTAINS ((COMPOSITION c CONTAINS OBSERVATION o))", "EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o")]
    [InlineData("EHR e CONTAINS COMPOSITION c CONTAINS (OBSERVATION o OR OBSERVATION p)", "EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o OR OBSERVATION p")]
    [InlineData("EHR e CONTAINS (COMPOSITION c CONTAINS OBSERVATION o) AND EVALUATION v", "EHR e CONTAINS (COMPOSITION c CONTAINS OBSERVATION o) AND EVALUATION v")]
    [InlineData("EHR e CONTAINS OBSERVATION o OR (OBSERVATION p AND EVALUATION v)", "EHR e CONTAINS OBSERVATION o OR OBSERVATION p AND EVALUATION v")]
    [InlineData("EHR e CONTAINS (OBSERVATION o OR OBSERVATION p) AND EVALUATION v", "EHR e CONTAINS (OBSERVATION o OR OBSERVATION p) AND EVALUATION v")]
    [InlineData("EHR e CONTAINS OBSERVATION o AND (OBSERVATION p AND EVALUATION v)", "EHR e CONTAINS OBSERVATION o AND (OBSERVATION p AND EVALUATION v)")]
    [InlineData("EHR e CONTAINS (OBSERVATION o AND (COMPOSITION c CONTAINS OBSERVATION p)) OR EVALUATION v", "EHR e CONTAINS OBSERVATION o AND (COMPOSITION c CONTAINS OBSERVATION p) OR EVALUATION v")]
    public void GivenContainment_WhenRendered_ThenOnlyGroupingThatChangesTheTreeIsEmitted(string from, string expected)
    {
        Aql.Parse("SELECT e FROM " + from).From.ToString().ShouldBe(expected);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(31)]
    public void GivenLegalContainmentNearTheDepthLimit_WhenRenderedAndReparsed_ThenTheRenderingStaysWithinTheLimit(int links)
    {
        // CONTAINS and parentheses share one depth counter: EHR's CONTAINS plus the chain below c reach 1 + links.
        StringBuilder from = new StringBuilder("EHR e CONTAINS COMPOSITION d AND COMPOSITION c");
        for (int i = 1; i <= links; i++)
        {
            from.Append(CultureInfo.InvariantCulture, $" CONTAINS SECTION s{i}");
        }

        AqlQuery parsed = Aql.Parse("SELECT e FROM " + from);
        string rendered = parsed.From.ToString();

        AqlParseResult reparsed = AqlParser.Parse("SELECT e FROM " + rendered);

        reparsed.Issues.ShouldBeEmpty(rendered);
        reparsed.Query.ShouldNotBeNull().From.ToString().ShouldBe(rendered);
        Shape(reparsed.Query.From).ShouldBe(Shape(parsed.From));
    }

    [Fact]
    public void GivenMaximumContainsChainEndingInAnd_WhenRendered_ThenTheTextIsUnchangedAndReparses()
    {
        StringBuilder from = new StringBuilder("EHR e");
        for (int i = 1; i < AqlParser.MaxNestingDepth; i++)
        {
            from.Append(CultureInfo.InvariantCulture, $" CONTAINS SECTION s{i}");
        }

        from.Append(" CONTAINS OBSERVATION o AND EVALUATION v");
        AqlQuery parsed = Aql.Parse("SELECT e FROM " + from);

        string rendered = parsed.From.ToString();

        rendered.ShouldBe(from.ToString());
        Aql.Parse("SELECT e FROM " + rendered).From.ToString().ShouldBe(rendered);
    }

    private static string Shape(AqlContainment node) => node switch
    {
        AqlClassExpression type => type.Variable + (type.Contains is null ? string.Empty : "{" + Shape(type.Contains) + "}"),
        AqlContainmentAnd and => "and(" + string.Join(",", and.Operands.Select(Shape)) + ")",
        AqlContainmentOr or => "or(" + string.Join(",", or.Operands.Select(Shape)) + ")",
        _ => throw new ArgumentOutOfRangeException(nameof(node), node.GetType().Name, "Unknown containment."),
    };

    private static AqlParameter Parameter() => new AqlParameter("p", At);

    private static AqlPath PlainPath(params string[] attributes) =>
        new AqlPath([.. attributes.Select(attribute => new AqlPathSegment(attribute, null, At))], At);

    private static AqlPredicate NodePredicate() => new AqlPredicate(new AqlNodeId("at0001", At), null, [], At);

    private static AqlPredicateComparison NodeIdComparison(AqlOperand value, AqlComparisonOperator comparisonOperator = AqlComparisonOperator.Equal) =>
        new AqlPredicateComparison(PlainPath("archetype_node_id"), comparisonOperator, value, At);

    private static AqlIdentifiedPath Path() =>
        new AqlIdentifiedPath("o", null, new AqlPath([new AqlPathSegment("value", null, At)], At), At);

    private static AqlComparison Comparison() => new AqlComparison(Path(), AqlComparisonOperator.Equal, Parameter(), At);

    private static AqlFunctionCall Now() => new AqlFunctionCall(AqlFunction.Now, [], At);

    private static AqlFunctionCall Terminology() =>
        new AqlFunctionCall(AqlFunction.Terminology, [new AqlStringLiteral("expand", At), new AqlStringLiteral("local", At), Parameter()], At);

    private static AqlQuery Query(int? limit, int? offset) => new AqlQuery(
        new AqlSelect(false, [new AqlColumn(Path(), null, At)], At),
        new AqlClassExpression("OBSERVATION", "o", null, null, null, At),
        null,
        ImmutableArray<AqlOrderBy>.Empty,
        limit,
        offset,
        At);
}
