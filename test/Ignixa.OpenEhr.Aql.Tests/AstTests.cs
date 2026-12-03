// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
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
    public void GivenImplicitEhrIdWithNonStringValue_WhenCreated_ThenArgumentExceptionIsThrown()
    {
        Should.Throw<ArgumentException>(() => AqlEhrIdPredicate.Implicit(new AqlIntegerLiteral(5, At)));
    }

    [Fact]
    public void GivenEhrIdPredicateWithOtherPath_WhenCreated_ThenArgumentExceptionIsThrown()
    {
        AqlPath path = new AqlPath([new AqlPathSegment("system_id", null, At), new AqlPathSegment("value", null, At)], At);

        Should.Throw<ArgumentException>(() => new AqlEhrIdPredicate(path, new AqlParameter("id", At), At));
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
        { "MIN without argument", () => new AqlAggregate(AqlAggregateFunction.Min, null, false, At) },
        { "MAX DISTINCT", () => new AqlAggregate(AqlAggregateFunction.Max, Path(), true, At) },
        { "COUNT DISTINCT *", () => new AqlAggregate(AqlAggregateFunction.Count, null, true, At) },
        { "reserved alias", () => new AqlColumn(Path(), "order", At) },
        { "empty select", () => new AqlSelect(false, [], At) },
        { "empty path", () => new AqlPath([], At) },
        { "invalid node id", () => new AqlNodeId("name", At) },
        { "invalid parameter name", () => new AqlParameter("ehr-id", At) },
        { "non-string LIKE pattern", () => new AqlLike(Path(), new AqlIntegerLiteral(1, At), At) },
        { "empty MATCHES list", () => new AqlMatches(Path(), [], At) },
        { "OFFSET without LIMIT", () => Query(limit: null, offset: 0) },
        { "LIMIT zero", () => Query(limit: 0, offset: null) },
        { "undefined operator", () => new AqlComparison(Path(), (AqlComparisonOperator)99, Parameter(), At) },
    };

    [Theory]
    [MemberData(nameof(InvalidConstructions))]
    public void GivenInvalidNode_WhenConstructed_ThenArgumentExceptionIsThrown(string scenario, Func<object> construct)
    {
        Should.Throw<ArgumentException>(construct, scenario);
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
    public void GivenContainment_WhenRenderedAndReparsed_ThenChildAndSiblingStructureIsPreserved(string from, string shape)
    {
        AqlQuery parsed = Aql.Parse("SELECT e FROM " + from);
        Shape(parsed.From).ShouldBe(shape);
        string rendered = parsed.From.ToString();

        AqlQuery reparsed = Aql.Parse("SELECT e FROM " + rendered);

        Shape(reparsed.From).ShouldBe(shape, rendered);
        reparsed.From.ToString().ShouldBe(rendered);
    }

    private static string Shape(AqlContainment node) => node switch
    {
        AqlClassExpression type => type.Variable + (type.Contains is null ? string.Empty : "{" + Shape(type.Contains) + "}"),
        AqlContainmentAnd and => "and(" + string.Join(",", and.Operands.Select(Shape)) + ")",
        AqlContainmentOr or => "or(" + string.Join(",", or.Operands.Select(Shape)) + ")",
        _ => throw new ArgumentOutOfRangeException(nameof(node), node.GetType().Name, "Unknown containment."),
    };

    private static AqlParameter Parameter() => new AqlParameter("p", At);

    private static AqlIdentifiedPath Path() =>
        new AqlIdentifiedPath("o", null, new AqlPath([new AqlPathSegment("value", null, At)], At), At);

    private static AqlComparison Comparison() => new AqlComparison(Path(), AqlComparisonOperator.Equal, Parameter(), At);

    private static AqlQuery Query(int? limit, int? offset) => new AqlQuery(
        new AqlSelect(false, [new AqlColumn(Path(), null, At)], At),
        new AqlClassExpression("OBSERVATION", "o", null, null, null, At),
        null,
        ImmutableArray<AqlOrderBy>.Empty,
        limit,
        offset,
        At);
}
