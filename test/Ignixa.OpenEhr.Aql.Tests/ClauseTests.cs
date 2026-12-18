// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

public class ClauseTests
{
    // AQL 1.1 §3.13.6.1: row_count and offset are integers with minima of 1 and 0, respectively.
    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 0", "LIMIT", 35)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT -1", "LIMIT", 35)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 1.0", "LIMIT", 35)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 2147483648", "LIMIT", 35)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 1e0 +", "LIMIT", 35)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT .1e1", "LIMIT", 35)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 1 OFFSET -1", "OFFSET", 44)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 1 OFFSET 0.0", "OFFSET", 44)]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 1 OFFSET -0e0 ~", "OFFSET", 44)]
    [InlineData("SELECT TOP 1.0 c FROM COMPOSITION c", "TOP", 12)]
    [InlineData("SELECT TOP 1E0 c FROM COMPOSITION c", "TOP", 12)]
    public void GivenInvalidWindowCount_WhenParsed_ThenSyntaxIssueNamesTheClauseAndStartsAtTheCount(string text, string clause, int column)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Message.ShouldStartWith($"{clause} takes an integer");
        issue.Position.ShouldBe(new AqlPosition(1, column));
    }

    [Fact]
    public void GivenOrderByWithEveryDirectionSpelling_WhenParsed_ThenDirectionsAreNormalised()
    {
        AqlQuery query = Aql.Parse(
            "SELECT c FROM COMPOSITION c ORDER BY c/a, c/b ASC, c/c ascending, c/d DESC, c/e Descending");

        query.OrderBy.Select(o => (o.Path.ToString(), o.Direction)).ShouldBe(
        [
            ("c/a", AqlSortDirection.Ascending),
            ("c/b", AqlSortDirection.Ascending),
            ("c/c", AqlSortDirection.Ascending),
            ("c/d", AqlSortDirection.Descending),
            ("c/e", AqlSortDirection.Descending),
        ]);
    }

    [Fact]
    public void GivenLimitAndOffset_WhenParsed_ThenBothAreKept()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM COMPOSITION c ORDER BY c/context/start_time/value DESC LIMIT 25 OFFSET 50");

        query.Limit.ShouldBe(25);
        query.Offset.ShouldBe(50);
    }

    [Fact]
    public void GivenLimitWithoutOffset_WhenParsed_ThenOffsetIsNull()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM COMPOSITION c LIMIT 1");

        query.Limit.ShouldBe(1);
        query.Offset.ShouldBeNull();
    }

    [Fact]
    public void GivenZeroOffset_WhenParsed_ThenOffsetIsZero()
    {
        Aql.Parse("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET 0").Offset.ShouldBe(0);
    }

    [Fact]
    public void GivenCountStar_WhenParsed_ThenAggregateHasNoArgument()
    {
        AqlColumn column = Aql.Parse("SELECT COUNT(*) AS total FROM EHR e CONTAINS COMPOSITION c").Select.Columns.ShouldHaveSingleItem();

        AqlAggregate count = column.Expression.ShouldBeOfType<AqlAggregate>();
        count.Function.ShouldBe(AqlAggregateFunction.Count);
        count.Argument.ShouldBeNull();
        count.Distinct.ShouldBeFalse();
        column.ToString().ShouldBe("COUNT(*) AS total");
    }

    [Fact]
    public void GivenCountDistinctMinAndMax_WhenParsed_ThenAggregatesKeepArgumentsAndDistinct()
    {
        AqlQuery query = Aql.Parse(
            "SELECT count(DISTINCT e/ehr_id/value) AS patients, MIN(o/time/value) AS first, Max(o/time/value) AS last " +
            "FROM EHR e CONTAINS OBSERVATION o");

        query.Select.Columns.Select(c => c.ToString()).ShouldBe(
        [
            "COUNT(DISTINCT e/ehr_id/value) AS patients",
            "MIN(o/time/value) AS first",
            "MAX(o/time/value) AS last",
        ]);
        query.Select.Columns[0].Expression.ShouldBeOfType<AqlAggregate>().Distinct.ShouldBeTrue();
    }

    [Fact]
    public void GivenDistinctSelectWithAggregateAndPath_WhenParsed_ThenSelectIsDistinct()
    {
        AqlQuery query = Aql.Parse("SELECT DISTINCT c/name/value, COUNT(o) FROM COMPOSITION c CONTAINS OBSERVATION o");

        query.Select.Distinct.ShouldBeTrue();
        query.Select.Columns[1].Expression.ShouldBeOfType<AqlAggregate>().Argument!.Variable.ShouldBe("o");
    }

    [Fact]
    public void GivenFullQuery_WhenParsed_ThenEveryClauseIsPopulated()
    {
        AqlQuery query = Aql.Parse("""
            SELECT c/uid/value AS id, o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude AS systolic
            FROM EHR e[ehr_id/value = $ehrId]
              CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]
                CONTAINS OBSERVATION o[openEHR-EHR-OBSERVATION.blood_pressure.v1]
            WHERE o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude >= 140
              AND c/context/start_time/value > '2024-01-01'
            ORDER BY c/context/start_time/value DESC
            LIMIT 10
            """);

        query.Where.ShouldBeOfType<AqlAnd>().Operands.Length.ShouldBe(2);
        query.OrderBy.ShouldHaveSingleItem().Direction.ShouldBe(AqlSortDirection.Descending);
        query.Limit.ShouldBe(10);
        query.From.EhrId.ShouldNotBeNull();
    }
}
