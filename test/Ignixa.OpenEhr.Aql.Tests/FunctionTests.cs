// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>Built-in functions, aggregates, literal and NULL values, and the MATCHES forms of AQL 1.1.</summary>
public class FunctionTests
{
    [Theory]
    [InlineData("SELECT LENGTH(c/name/value) FROM COMPOSITION c", "SELECT LENGTH(c/name/value) FROM COMPOSITION c")]
    [InlineData("select contains(c/a, 'x'), position('x', c/a) from COMPOSITION c", "SELECT CONTAINS(c/a, 'x'), POSITION('x', c/a) FROM COMPOSITION c")]
    [InlineData("SELECT SUBSTRING(c/a, 1, 3), SUBSTRING(c/a, 2) FROM COMPOSITION c", "SELECT SUBSTRING(c/a, 1, 3), SUBSTRING(c/a, 2) FROM COMPOSITION c")]
    [InlineData("SELECT CONCAT(c/a), CONCAT(c/a, \"-\", $p) FROM COMPOSITION c", "SELECT CONCAT(c/a), CONCAT(c/a, '-', $p) FROM COMPOSITION c")]
    [InlineData("SELECT concat_ws('-', c/a, 'x', $p) AS k FROM COMPOSITION c", "SELECT CONCAT_WS('-', c/a, 'x', $p) AS k FROM COMPOSITION c")]
    [InlineData("SELECT ABS(o/v), MOD(o/v, 2), CEIL(o/v), FLOOR(o/v), ROUND(o/v), ROUND(o/v, 2) FROM OBSERVATION o", "SELECT ABS(o/v), MOD(o/v, 2), CEIL(o/v), FLOOR(o/v), ROUND(o/v), ROUND(o/v, 2) FROM OBSERVATION o")]
    [InlineData("SELECT current_date(), CURRENT_TIME(), CURRENT_DATE_TIME(), NOW(), CURRENT_TIMEZONE() FROM COMPOSITION c", "SELECT CURRENT_DATE(), CURRENT_TIME(), CURRENT_DATE_TIME(), NOW(), CURRENT_TIMEZONE() FROM COMPOSITION c")]
    [InlineData("SELECT TERMINOLOGY('expand', 'hl7.org/fhir/R4', 'url=http://snomed.info/sct?fhir_vs=isa/50697003') FROM COMPOSITION c", "SELECT TERMINOLOGY('expand', 'hl7.org/fhir/R4', 'url=http://snomed.info/sct?fhir_vs=isa/50697003') FROM COMPOSITION c")]
    [InlineData("SELECT ABS(ROUND(MOD(o/v, -3), 1)) FROM OBSERVATION o", "SELECT ABS(ROUND(MOD(o/v, -3), 1)) FROM OBSERVATION o")]
    [InlineData("SELECT LENGTH(CONCAT(o/data[at0001]/value, NULL, true, 1.5)) FROM OBSERVATION o", "SELECT LENGTH(CONCAT(o/data[at0001]/value, NULL, true, 1.5)) FROM OBSERVATION o")]
    [InlineData("SELECT LENGTH( c/a ) FROM COMPOSITION c", "SELECT LENGTH(c/a) FROM COMPOSITION c")]
    public void GivenFunctionColumn_WhenParsed_ThenItIsAFunctionCallThatRoundTrips(string text, string canonical)
    {
        AqlQuery query = Aql.Parse(text);

        query.Select.Columns.ShouldAllBe(column => column.Expression is AqlFunctionCall);
        query.ToString().ShouldBe(canonical);
        Aql.Parse(canonical).ToString().ShouldBe(canonical);
    }

    [Fact]
    public void GivenSubstringColumn_WhenParsed_ThenFunctionArgumentsAndAliasAreTyped()
    {
        AqlColumn column = Aql.Parse("SELECT SUBSTRING(c/a, 1, 3) AS s FROM COMPOSITION c").Select.Columns.ShouldHaveSingleItem();

        AqlFunctionCall call = column.Expression.ShouldBeOfType<AqlFunctionCall>();
        call.Function.ShouldBe(AqlFunction.Substring);
        call.Position.ShouldBe(new AqlPosition(1, 8));
        call.Arguments.Length.ShouldBe(3);
        call.Arguments[0].ShouldBeOfType<AqlIdentifiedPath>().ToString().ShouldBe("c/a");
        call.Arguments[1].ShouldBeOfType<AqlIntegerLiteral>().Value.ShouldBe(1);
        call.Arguments[2].ShouldBeOfType<AqlIntegerLiteral>().Value.ShouldBe(3);
        column.Alias.ShouldBe("s");
    }

    [Theory]
    [InlineData(AqlFunction.Length, "LENGTH")]
    [InlineData(AqlFunction.ConcatWs, "CONCAT_WS")]
    [InlineData(AqlFunction.CurrentDateTime, "CURRENT_DATE_TIME")]
    [InlineData(AqlFunction.CurrentTimezone, "CURRENT_TIMEZONE")]
    [InlineData(AqlFunction.Terminology, "TERMINOLOGY")]
    public void GivenFunction_WhenNameRequested_ThenItIsTheAqlSpelling(AqlFunction function, string name)
    {
        AqlFunctionCall.NameOf(function).ShouldBe(name);
    }

    [Fact]
    public void GivenEveryAggregate_WhenParsed_ThenSumAndAvgAreAggregatesBesideCountMinAndMax()
    {
        AqlQuery query = Aql.Parse("SELECT sum(o/v), AVG(o/v), COUNT(*), COUNT(DISTINCT o/v), MIN(o/v), MAX(o/v) FROM OBSERVATION o");

        query.Select.Columns.Select(column => column.Expression.ShouldBeOfType<AqlAggregate>().Function).ShouldBe(
        [
            AqlAggregateFunction.Sum,
            AqlAggregateFunction.Avg,
            AqlAggregateFunction.Count,
            AqlAggregateFunction.Count,
            AqlAggregateFunction.Min,
            AqlAggregateFunction.Max,
        ]);
        query.ToString().ShouldBe("SELECT SUM(o/v), AVG(o/v), COUNT(*), COUNT(DISTINCT o/v), MIN(o/v), MAX(o/v) FROM OBSERVATION o");
    }

    [Fact]
    public void GivenOriginalAggregateEnumValues_WhenRead_ThenTheyAreUnchangedAndSumAndAvgAreAppended()
    {
        ((int)AqlAggregateFunction.Count).ShouldBe(0);
        ((int)AqlAggregateFunction.Min).ShouldBe(1);
        ((int)AqlAggregateFunction.Max).ShouldBe(2);
        ((int)AqlAggregateFunction.Sum).ShouldBe(3);
        ((int)AqlAggregateFunction.Avg).ShouldBe(4);
    }

    [Theory]
    [InlineData("SELECT true AS dangerousBP, \"alert\" as indication, count(*) as counter FROM COMPOSITION c", "SELECT true AS dangerousBP, 'alert' AS indication, COUNT(*) AS counter FROM COMPOSITION c")]
    [InlineData("SELECT NULL, 1, -2.5, false, 'x' FROM COMPOSITION c", "SELECT NULL, 1, -2.5, false, 'x' FROM COMPOSITION c")]
    [InlineData("SELECT null AS nothing, c FROM COMPOSITION c", "SELECT NULL AS nothing, c FROM COMPOSITION c")]
    public void GivenLiteralColumns_WhenParsed_ThenTheyAreLiteralColumnsThatRoundTrip(string text, string canonical)
    {
        AqlQuery query = Aql.Parse(text);

        query.ToString().ShouldBe(canonical);
        Aql.Parse(canonical).ToString().ShouldBe(canonical);
    }

    [Fact]
    public void GivenNullColumn_WhenParsed_ThenItIsANullLiteralColumnExpression()
    {
        AqlColumn column = Aql.Parse("SELECT NULL AS n FROM COMPOSITION c").Select.Columns.ShouldHaveSingleItem();

        AqlNullLiteral literal = column.Expression.ShouldBeOfType<AqlNullLiteral>();
        literal.Position.ShouldBe(new AqlPosition(1, 8));
        literal.ToString().ShouldBe("NULL");
    }

    [Theory]
    [InlineData("LENGTH(c/name/value) > 3", "LENGTH(c/name/value) > 3")]
    [InlineData("c/a > current_date()", "c/a > CURRENT_DATE()")]
    [InlineData("TERMINOLOGY('validate', 'hl7.org/fhir/4.0', 'system=http://snomed.info/sct&code=122298005') = true", "TERMINOLOGY('validate', 'hl7.org/fhir/4.0', 'system=http://snomed.info/sct&code=122298005') = true")]
    [InlineData("CONTAINS(c/name/value, 'x') = true", "CONTAINS(c/name/value, 'x') = true")]
    [InlineData("ABS(o/v) = ABS(o/w)", "ABS(o/v) = ABS(o/w)")]
    [InlineData("MOD(o/v, 2) != $p", "MOD(o/v, 2) != $p")]
    [InlineData("ROUND(o/v, 1) <= o/w", "ROUND(o/v, 1) <= o/w")]
    [InlineData("NOW() >= c/context/start_time/value", "NOW() >= c/context/start_time/value")]
    public void GivenFunctionInComparison_WhenParsed_ThenItIsAFunctionComparisonThatRoundTrips(string condition, string canonical)
    {
        AqlCondition where = Aql.Where(condition);

        where.ShouldBeOfType<AqlFunctionComparison>();
        where.ToString().ShouldBe(canonical);
        Aql.Where(canonical).ToString().ShouldBe(canonical);
    }

    [Fact]
    public void GivenFunctionLeftComparison_WhenParsed_ThenOperandsAndOperatorAreTyped()
    {
        AqlFunctionComparison comparison = Aql.Where("LENGTH(c/name/value) > 3").ShouldBeOfType<AqlFunctionComparison>();

        comparison.Left.ShouldBeOfType<AqlFunctionCall>().Function.ShouldBe(AqlFunction.Length);
        comparison.Operator.ShouldBe(AqlComparisonOperator.GreaterThan);
        comparison.Right.ShouldBeOfType<AqlIntegerLiteral>().Value.ShouldBe(3);
        comparison.Position.ShouldBe(new AqlPosition(1, 73));
    }

    [Fact]
    public void GivenPathComparedWithFunction_WhenParsed_ThenLeftStaysAPathAndRightIsTheCall()
    {
        AqlFunctionComparison comparison = Aql.Where("c/a > CURRENT_DATE()").ShouldBeOfType<AqlFunctionComparison>();

        comparison.Left.ShouldBeOfType<AqlIdentifiedPath>();
        comparison.Right.ShouldBeOfType<AqlFunctionCall>().Arguments.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFunctionComparisonsMixedWithBooleanOperators_WhenParsed_ThenNotBindsTighterThanAndWhichBindsTighterThanOr()
    {
        AqlCondition where = Aql.Where("NOT LENGTH(c/a) > 1 AND c/b = 1 OR ABS(c/c) < 2 OR c/d = NULL");

        AqlOr or = where.ShouldBeOfType<AqlOr>();
        or.Operands.Length.ShouldBe(3);
        AqlAnd and = or.Operands[0].ShouldBeOfType<AqlAnd>();
        and.Operands[0].ShouldBeOfType<AqlNot>().Operand.ShouldBeOfType<AqlFunctionComparison>();
        and.Operands[1].ShouldBeOfType<AqlComparison>();
        or.Operands[1].ShouldBeOfType<AqlFunctionComparison>();
        or.Operands[2].ShouldBeOfType<AqlComparison>().Right.ShouldBeOfType<AqlNullLiteral>();
        where.ToString().ShouldBe("NOT LENGTH(c/a) > 1 AND c/b = 1 OR ABS(c/c) < 2 OR c/d = NULL");
    }

    [Fact]
    public void GivenParenthesizedFunctionComparisonsUnderNot_WhenParsed_ThenGroupingIsPreservedInRendering()
    {
        AqlCondition where = Aql.Where("NOT (LENGTH(c/a) > 1 OR c/b = 1) AND (ABS(c/c) < 2 OR c/d = 2)");

        where.ToString().ShouldBe("NOT (LENGTH(c/a) > 1 OR c/b = 1) AND (ABS(c/c) < 2 OR c/d = 2)");
    }

    [Theory]
    [InlineData("c/a = NULL", "c/a = NULL")]
    [InlineData("c/a != null", "c/a != NULL")]
    public void GivenNullOnTheRightOfAComparison_WhenParsed_ThenItIsANullLiteral(string condition, string canonical)
    {
        AqlComparison comparison = Aql.Where(condition).ShouldBeOfType<AqlComparison>();

        comparison.Right.ShouldBeOfType<AqlNullLiteral>();
        comparison.ToString().ShouldBe(canonical);
    }

    [Fact]
    public void GivenNullInPathPredicateAndMatchesList_WhenParsed_ThenItIsANullLiteral()
    {
        AqlQuery query = Aql.Parse("SELECT o/items[name/value=NULL]/value FROM OBSERVATION o WHERE o/x MATCHES {1, NULL}");

        query.ToString().ShouldBe("SELECT o/items[name/value=NULL]/value FROM OBSERVATION o WHERE o/x MATCHES {1, NULL}");
        query.Where.ShouldBeOfType<AqlMatches>().Values[1].ShouldBeOfType<AqlNullLiteral>();
    }

    [Theory]
    [InlineData("c/a MATCHES {terminology://snomed-ct/hierarchy?rootConceptId=50043002}", "terminology://snomed-ct/hierarchy?rootConceptId=50043002")]
    [InlineData("c/a matches { terminology://snomed-ct/hierarchy?rootConceptId=50043002 }", "terminology://snomed-ct/hierarchy?rootConceptId=50043002")]
    [InlineData("c/a MATCHES {http://snomed.info/id/12345}", "http://snomed.info/id/12345")]
    [InlineData("c/a MATCHES {urn:oid:2.16.840.1.113883.6.96}", "urn:oid:2.16.840.1.113883.6.96")]
    public void GivenUriInMatches_WhenParsed_ThenItIsAMatchesUriConditionThatRoundTrips(string condition, string uri)
    {
        AqlMatchesUri matches = Aql.Where(condition).ShouldBeOfType<AqlMatchesUri>();

        matches.Uri.ShouldBe(uri);
        matches.Left.ToString().ShouldBe("c/a");
        matches.ToString().ShouldBe("c/a MATCHES {" + uri + "}");
        Aql.Where(matches.ToString()).ShouldBeOfType<AqlMatchesUri>().Uri.ShouldBe(uri);
    }

    [Fact]
    public void GivenUriInMatchesOnLaterLine_WhenParsed_ThenFollowingTokensKeepTheirPositions()
    {
        AqlIssue issue = Aql.SingleIssue("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {\r\n  http://x/y\r\n} ~");

        issue.Position.ShouldBe(new AqlPosition(3, 3));
    }

    [Theory]
    [InlineData("c/a MATCHES TERMINOLOGY('expand', 'hl7.org/fhir/4.0', 'url=http://snomed.info/sct?fhir_vs=isa/50697003')", 1)]
    [InlineData("c/a MATCHES {TERMINOLOGY('expand', 'hl7.org/fhir/4.0', 'url=http://snomed.info/sct?fhir_vs=isa/50697003')}", 1)]
    [InlineData("c/a MATCHES {'http://snomed.info/sct|42', TERMINOLOGY('expand', 'hl7.org/fhir/4.0', $url), $p}", 3)]
    public void GivenTerminologyInMatches_WhenParsed_ThenItIsAMatchesTerminologyConditionThatRendersBraced(string condition, int values)
    {
        AqlMatchesTerminology matches = Aql.Where(condition).ShouldBeOfType<AqlMatchesTerminology>();

        matches.Values.Length.ShouldBe(values);
        matches.Values.OfType<AqlFunctionCall>().ShouldHaveSingleItem().Function.ShouldBe(AqlFunction.Terminology);
        matches.ToString().ShouldStartWith("c/a MATCHES {");
        Aql.Where(matches.ToString()).ToString().ShouldBe(matches.ToString());
    }

    [Theory]
    [InlineData("SELECT LENGTH(c/a, c/b) FROM COMPOSITION c", 8, "LENGTH takes 1 argument(s), found 2.")]
    [InlineData("SELECT SUBSTRING(c/a) FROM COMPOSITION c", 8, "SUBSTRING takes 2 to 3 argument(s), found 1.")]
    [InlineData("SELECT SUBSTRING(c/a, 1, 2, 3) FROM COMPOSITION c", 8, "SUBSTRING takes 2 to 3 argument(s), found 4.")]
    [InlineData("SELECT CONCAT() FROM COMPOSITION c", 8, "CONCAT takes at least 1 argument(s), found 0.")]
    [InlineData("SELECT CONCAT_WS('-') FROM COMPOSITION c", 8, "CONCAT_WS takes at least 2 argument(s), found 1.")]
    [InlineData("SELECT NOW(1) FROM COMPOSITION c", 8, "NOW takes 0 argument(s), found 1.")]
    [InlineData("SELECT MOD(o/v) FROM OBSERVATION o", 8, "MOD takes 2 argument(s), found 1.")]
    [InlineData("SELECT TERMINOLOGY('a', 'b') FROM COMPOSITION c", 8, "TERMINOLOGY takes 3 argument(s), found 2.")]
    [InlineData("SELECT TERMINOLOGY(c/a, 'b', 'c') FROM COMPOSITION c", 20, "TERMINOLOGY arguments are strings or parameters")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a > ABS(c/b, 1)", 41, "ABS takes 1 argument(s), found 2.")]
    [InlineData("SELECT LENGTH(c/a FROM COMPOSITION c", 19, "Expected ',' or ')'")]
    [InlineData("SELECT LENGTH(c/a,) FROM COMPOSITION c", 19, "Expected a function argument")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE LENGTH(c/a)", 46, "Expected a comparison operator")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE TERMINOLOGY('a', 'b', 'c')", 61, "Expected a comparison operator")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a LIKE NULL", 44, "LIKE takes a string or parameter pattern")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {terminology://x , 'a'}", 64, "Expected '}'")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {other}", 48, "Expected a literal, parameter, URI, or TERMINOLOGY() in MATCHES")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {'a', http://x}", 53, "Expected a literal, parameter, or TERMINOLOGY() in MATCHES")]
    public void GivenMalformedFunctionOrValue_WhenParsed_ThenSingleSyntaxIssueHasPositionAndMessage(string text, int column, string message)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Message.ShouldContain(message);
        issue.Position.ShouldBe(new AqlPosition(1, column));
    }

    [Theory]
    [InlineData("SELECT $p FROM COMPOSITION c", "parameter column", 8)]
    [InlineData("SELECT FOO(c/a) FROM COMPOSITION c", "FOO() function", 8)]
    [InlineData("SELECT LENGTH(COUNT(c/a)) FROM COMPOSITION c", "COUNT() function", 15)]
    [InlineData("SELECT LENGTH(FOO()) FROM COMPOSITION c", "FOO() function", 15)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE COUNT(c/a) > 1", "COUNT() function", 35)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a > SUM(c/b)", "SUM() function", 41)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE LENGTH(c/a) LIKE 'x'", "function with LIKE or MATCHES", 35)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE LENGTH(c/a) MATCHES {1}", "function with LIKE or MATCHES", 35)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {LENGTH(c/b)}", "LENGTH() function", 48)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES LENGTH(c/b)", "LENGTH() function", 47)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE EXISTS LENGTH(c/b)", "LENGTH() function", 42)]
    [InlineData("SELECT c FROM COMPOSITION c ORDER BY LENGTH(c/a)", "LENGTH() function", 38)]
    [InlineData("SELECT COUNT(LENGTH(c/a)) FROM COMPOSITION c", "LENGTH() function", 14)]
    public void GivenFunctionOutsideSupportedPositions_WhenParsed_ThenSingleUnsupportedIssueNamesConstructAndPosition(string text, string construct, int column)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe(construct);
        issue.Position.ShouldBe(new AqlPosition(1, column));
    }

    [Fact]
    public void GivenUndefinedVariablesInsideNestedFunctionArguments_WhenParsed_ThenEveryUseIsReported()
    {
        AqlParseResult result = AqlParser.Parse(
            "SELECT LENGTH(CONCAT(x/a, c/b)) FROM COMPOSITION c WHERE ABS(y/a) > ABS(MOD(z/b, 2)) AND w/a MATCHES {terminology://x} AND v/a MATCHES {TERMINOLOGY('a', 'b', 'c')} AND c/a < NOW()");

        result.Issues.Select(i => (i.Kind, i.Message, i.Position.Column)).ShouldBe(
        [
            (AqlIssueKind.Semantic, "Variable 'x' is not defined in FROM.", 22),
            (AqlIssueKind.Semantic, "Variable 'y' is not defined in FROM.", 62),
            (AqlIssueKind.Semantic, "Variable 'z' is not defined in FROM.", 77),
            (AqlIssueKind.Semantic, "Variable 'w' is not defined in FROM.", 90),
            (AqlIssueKind.Semantic, "Variable 'v' is not defined in FROM.", 124),
        ]);
    }

    [Fact]
    public void GivenFunctionsNestedToMaximumDepth_WhenParsed_ThenItSucceeds()
    {
        string text = "SELECT " + Repeat("ABS(", AqlParser.MaxNestingDepth) + "o/v" + Repeat(")", AqlParser.MaxNestingDepth) + " FROM OBSERVATION o";

        Aql.Parse(text).Select.Columns.ShouldHaveSingleItem().Expression.ShouldBeOfType<AqlFunctionCall>();
    }

    [Fact]
    public void GivenFunctionsNestedBeyondMaximumDepth_WhenParsed_ThenLimitIssueIsAtTheFirstCallTooDeep()
    {
        int depth = AqlParser.MaxNestingDepth + 1;
        string text = "SELECT " + Repeat("ABS(", depth) + "o/v" + Repeat(")", depth) + " FROM OBSERVATION o";

        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
        issue.Position.ShouldBe(new AqlPosition(1, 8 + (AqlParser.MaxNestingDepth * 4)));
    }

    [Fact]
    public void GivenFunctionNestingInsideParenthesizedNotConditions_WhenTheirSumExceedsTheLimit_ThenTheSharedDepthCounterRejectsIt()
    {
        int half = AqlParser.MaxNestingDepth / 2;
        string condition = Repeat("(", half) + Repeat("ABS(", half + 1) + "c/a" + Repeat(")", half + 1) + " > 1" + Repeat(")", half);

        AqlIssue issue = Aql.SingleIssue(Aql.WhereText(condition));

        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
    }

    private static string Repeat(string value, int count) => string.Concat(Enumerable.Repeat(value, count));
}
