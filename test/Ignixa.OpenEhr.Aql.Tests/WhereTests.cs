// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Aql.Tests;

public class WhereTests
{
    [Theory]
    [InlineData("=", AqlComparisonOperator.Equal)]
    [InlineData("!=", AqlComparisonOperator.NotEqual)]
    [InlineData("<", AqlComparisonOperator.LessThan)]
    [InlineData("<=", AqlComparisonOperator.LessThanOrEqual)]
    [InlineData(">", AqlComparisonOperator.GreaterThan)]
    [InlineData(">=", AqlComparisonOperator.GreaterThanOrEqual)]
    public void GivenComparisonOperator_WhenParsed_ThenOperatorIsRecognised(string symbol, AqlComparisonOperator expected)
    {
        AqlComparison comparison = Aql.Where($"o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude {symbol} 140")
            .ShouldBeOfType<AqlComparison>();

        comparison.Operator.ShouldBe(expected);
        comparison.Right.ShouldBeOfType<AqlIntegerLiteral>().Value.ShouldBe(140);
        comparison.ToString().ShouldEndWith($"/value/magnitude {symbol} 140");
    }

    [Fact]
    public void GivenNegativeAndRealNumbers_WhenParsed_ThenLiteralsKeepSignAndDigits()
    {
        AqlAnd and = Aql.Where("o/value/magnitude > -12 AND o/value/magnitude < 37.50 AND o/value/precision = -0.25")
            .ShouldBeOfType<AqlAnd>();

        ((AqlComparison)and.Operands[0]).Right.ShouldBeOfType<AqlIntegerLiteral>().Value.ShouldBe(-12);
        AqlRealLiteral real = ((AqlComparison)and.Operands[1]).Right.ShouldBeOfType<AqlRealLiteral>();
        real.Value.ShouldBe(37.50m);
        real.ToString().ShouldBe("37.50");
        ((AqlComparison)and.Operands[2]).Right.ShouldBeOfType<AqlRealLiteral>().Value.ShouldBe(-0.25m);
    }

    [Theory]
    [InlineData("0.0000000000000000000000000001", "0.0000000000000000000000000001")]
    [InlineData("79228162514264337593543950335.0", "79228162514264337593543950335")]
    [InlineData("7922816251426433759354395033.5", "7922816251426433759354395033.5")]
    [InlineData("1.00000000000000000000000000000000", "1")]
    [InlineData("-0.0", "0")]
    public void GivenRealLiteralDecimalHoldsExactly_WhenParsed_ThenValueIsExact(string literal, string expected)
    {
        AqlComparison comparison = Aql.Where("o/value/magnitude = " + literal).ShouldBeOfType<AqlComparison>();

        comparison.Right.ShouldBeOfType<AqlRealLiteral>().Value.ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("79228162514264337593543950335.0")]
    [InlineData("1.0")]
    [InlineData("-2.50")]
    [InlineData("0.0000000000000000000000000001")]
    [InlineData("1.00000000000000000000000000000000")]
    [InlineData("-0.0")]
    public void GivenParsedRealLiteral_WhenRenderedAndReparsed_ThenItIsStillARealWithTheSameValue(string literal)
    {
        AqlRealLiteral parsed = Real(literal);

        AqlRealLiteral reparsed = Real(parsed.ToString());

        reparsed.Value.ShouldBe(parsed.Value);
        parsed.ToString().ShouldContain('.');
    }

    [Theory]
    [InlineData("5", "5.0")]
    [InlineData("-12", "-12.0")]
    [InlineData("79228162514264337593543950335", "79228162514264337593543950335.0")]
    [InlineData("2.5", "2.5")]
    public void GivenConstructedRealWithoutFraction_WhenRendered_ThenItKeepsADecimalPointAndReparsesAsReal(string value, string expected)
    {
        AqlRealLiteral real = new AqlRealLiteral(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), new AqlPosition(1, 1));

        real.ToString().ShouldBe(expected);
        Real(real.ToString()).Value.ShouldBe(real.Value);
    }

    private static AqlRealLiteral Real(string literal) =>
        Aql.Where("o/value/magnitude = " + literal).ShouldBeOfType<AqlComparison>().Right.ShouldBeOfType<AqlRealLiteral>();

    [Fact]
    public void GivenSingleAndDoubleQuotedStringsWithEscapes_WhenParsed_ThenValuesAreUnescaped()
    {
        AqlOr or = Aql.Where("c/name/value = 'O\\'Brien review' OR c/name/value = \"say \\\"hi\\\"\"").ShouldBeOfType<AqlOr>();

        AqlStringLiteral first = ((AqlComparison)or.Operands[0]).Right.ShouldBeOfType<AqlStringLiteral>();
        first.Value.ShouldBe("O'Brien review");
        first.ToString().ShouldBe("'O\\'Brien review'");
        ((AqlComparison)or.Operands[1]).Right.ShouldBeOfType<AqlStringLiteral>().Value.ShouldBe("say \"hi\"");
    }

    [Theory]
    [InlineData("2024-02-29", AqlTemporalKind.Date)]
    [InlineData("07:45", AqlTemporalKind.Time)]
    [InlineData("07:45:10.250+01:00", AqlTemporalKind.Time)]
    [InlineData("2024-02-29T07:45:10Z", AqlTemporalKind.DateTime)]
    [InlineData("23:59:60", AqlTemporalKind.Time)]
    [InlineData("23:59:60Z", AqlTemporalKind.Time)]
    [InlineData("23:59:60.250", AqlTemporalKind.Time)]
    [InlineData("23:59:60.250+00:00", AqlTemporalKind.Time)]
    [InlineData("2016-12-31T23:59:60", AqlTemporalKind.DateTime)]
    [InlineData("2016-12-31T23:59:60Z", AqlTemporalKind.DateTime)]
    [InlineData("2016-12-31T23:59:60.250", AqlTemporalKind.DateTime)]
    [InlineData("2016-12-31T23:59:60.250+00:00", AqlTemporalKind.DateTime)]
    [InlineData("23:59:61.250Z", AqlTemporalKind.None)]
    [InlineData("2016-12-31T23:59:61.250Z", AqlTemporalKind.None)]
    [InlineData("24:00:00", AqlTemporalKind.None)]
    [InlineData("2016-12-31T24:00:00", AqlTemporalKind.None)]
    [InlineData("2024-13-01", AqlTemporalKind.None)]
    [InlineData("week 7", AqlTemporalKind.None)]
    public void GivenStringLiteral_WhenParsed_ThenTemporalShapeIsClassified(string value, AqlTemporalKind expected)
    {
        AssertTemporalLiteral(value, expected);
    }

    [Theory]
    [InlineData("2023-02-29", false)]
    [InlineData("2024-02-30", false)]
    [InlineData("2024-04-31", false)]
    [InlineData("1900-02-29", false)]
    [InlineData("2024-02-29", true)]
    [InlineData("2000-02-29", true)]
    [InlineData("0000-02-29", true)]
    public void GivenCalendarDate_WhenParsed_ThenTemporalClassificationAgreesWithRm(string date, bool isValid)
    {
        var dateTime = $"{date}T23:59:60.250Z";

        Iso8601Date.TryParse(date, out _).ShouldBe(isValid);
        Iso8601DateTime.TryParse(dateTime, out _).ShouldBe(isValid);
        AssertTemporalLiteral(date, isValid ? AqlTemporalKind.Date : AqlTemporalKind.None);
        AssertTemporalLiteral(dateTime, isValid ? AqlTemporalKind.DateTime : AqlTemporalKind.None);
    }

    private static void AssertTemporalLiteral(string value, AqlTemporalKind expected)
    {
        var literal = Aql.Where($"c/context/start_time/value >= '{value}'").ShouldBeOfType<AqlComparison>()
            .Right.ShouldBeOfType<AqlStringLiteral>();

        literal.Temporal.ShouldBe(expected);
        literal.Value.ShouldBe(value);
        literal.ToString().ShouldBe($"'{value}'");
    }

    [Fact]
    public void GivenBooleanParameterAndPathOperands_WhenParsed_ThenRightOperandKindsAreKept()
    {
        AqlAnd and = Aql.Where("o/is_final = TRUE AND c/language/code_string = $language AND o/time/value > c/context/start_time/value")
            .ShouldBeOfType<AqlAnd>();

        ((AqlComparison)and.Operands[0]).Right.ShouldBeOfType<AqlBooleanLiteral>().Value.ShouldBeTrue();
        ((AqlComparison)and.Operands[1]).Right.ShouldBeOfType<AqlParameter>().Name.ShouldBe("language");
        ((AqlComparison)and.Operands[2]).Right.ShouldBeOfType<AqlIdentifiedPath>().ToString().ShouldBe("c/context/start_time/value");
    }

    [Fact]
    public void GivenMixedLogicalOperators_WhenParsed_ThenNotBindsTighterThanAndWhichBindsTighterThanOr()
    {
        AqlCondition condition = Aql.Where("o/a = 1 AND o/b = 2 OR NOT o/c = 3 AND o/d = 4");

        condition.ToString().ShouldBe("o/a = 1 AND o/b = 2 OR NOT o/c = 3 AND o/d = 4");
        Shape(condition).ShouldBe("or(and(o/a = 1,o/b = 2),and(not(o/c = 3),o/d = 4))");
    }

    [Theory]
    [InlineData("o/a = 1 AND o/b = 2 OR o/c = 3", "o/a = 1 AND o/b = 2 OR o/c = 3", "or(and(o/a = 1,o/b = 2),o/c = 3)")]
    [InlineData("o/a = 1 OR o/b = 2 AND o/c = 3", "o/a = 1 OR o/b = 2 AND o/c = 3", "or(o/a = 1,and(o/b = 2,o/c = 3))")]
    [InlineData("(o/a = 1 OR o/b = 2) AND o/c = 3", "(o/a = 1 OR o/b = 2) AND o/c = 3", "and(or(o/a = 1,o/b = 2),o/c = 3)")]
    [InlineData("o/a = 1 AND (o/b = 2 OR o/c = 3)", "o/a = 1 AND (o/b = 2 OR o/c = 3)", "and(o/a = 1,or(o/b = 2,o/c = 3))")]
    [InlineData("(o/a = 1 AND o/b = 2) AND o/c = 3", "(o/a = 1 AND o/b = 2) AND o/c = 3", "and(and(o/a = 1,o/b = 2),o/c = 3)")]
    [InlineData("o/a = 1 AND (o/b = 2 AND o/c = 3)", "o/a = 1 AND (o/b = 2 AND o/c = 3)", "and(o/a = 1,and(o/b = 2,o/c = 3))")]
    [InlineData("o/a = 1 OR (o/b = 2 OR o/c = 3)", "o/a = 1 OR (o/b = 2 OR o/c = 3)", "or(o/a = 1,or(o/b = 2,o/c = 3))")]
    [InlineData("(o/a = 1 OR o/b = 2) OR o/c = 3", "(o/a = 1 OR o/b = 2) OR o/c = 3", "or(or(o/a = 1,o/b = 2),o/c = 3)")]
    [InlineData("NOT (o/a = 1 AND o/b = 2)", "NOT (o/a = 1 AND o/b = 2)", "not(and(o/a = 1,o/b = 2))")]
    [InlineData("NOT (o/a = 1 OR o/b = 2) AND o/c = 3", "NOT (o/a = 1 OR o/b = 2) AND o/c = 3", "and(not(or(o/a = 1,o/b = 2)),o/c = 3)")]
    [InlineData("NOT (NOT (o/a = 1))", "NOT NOT o/a = 1", "not(not(o/a = 1))")]
    [InlineData("(NOT o/a = 1) AND o/b = 2", "NOT o/a = 1 AND o/b = 2", "and(not(o/a = 1),o/b = 2)")]
    [InlineData("((o/a = 1))", "o/a = 1", "o/a = 1")]
    [InlineData("NOT EXISTS o/x AND o/y LIKE 'z' OR (o/w MATCHES {1})", "NOT EXISTS o/x AND o/y LIKE 'z' OR o/w MATCHES {1}", "or(and(not(EXISTS o/x),o/y LIKE 'z'),o/w MATCHES {1})")]
    [InlineData("o/a = 1 AND NOT (o/b = 2 OR o/c = 3) OR o/d = 4", "o/a = 1 AND NOT (o/b = 2 OR o/c = 3) OR o/d = 4", "or(and(o/a = 1,not(or(o/b = 2,o/c = 3))),o/d = 4)")]
    public void GivenWhere_WhenRenderedAndReparsed_ThenOnlyParenthesesThatChangeTheTreeAreEmittedAndShapeIsPreserved(
        string where,
        string expected,
        string shape)
    {
        AqlCondition parsed = Aql.Where(where);
        Shape(parsed).ShouldBe(shape);

        string rendered = parsed.ToString();

        rendered.ShouldBe(expected);
        AqlCondition reparsed = Aql.Where(rendered);
        Shape(reparsed).ShouldBe(shape, rendered);
        reparsed.ToString().ShouldBe(rendered);
    }

    [Fact]
    public void GivenMaximumDepthOfNegations_WhenRenderedAndReparsed_ThenTheTextIsUnchangedAndReparses()
    {
        string where = string.Concat(Enumerable.Repeat("NOT ", AqlParser.MaxNestingDepth)) + "o/a = 1";
        AqlCondition parsed = Aql.Where(where);

        string rendered = parsed.ToString();

        rendered.ShouldBe(where);
        Shape(Aql.Where(rendered)).ShouldBe(Shape(parsed));
    }

    [Fact]
    public void GivenNegationsBelowMaximumDepthOverAGroup_WhenRenderedAndReparsed_ThenTheGroupIsTheOnlyParenthesis()
    {
        string where = string.Concat(Enumerable.Repeat("NOT ", AqlParser.MaxNestingDepth - 1)) + "(o/a = 1 OR o/b = 2)";
        AqlCondition parsed = Aql.Where(where);

        string rendered = parsed.ToString();

        rendered.ShouldBe(where);
        Shape(Aql.Where(rendered)).ShouldBe(Shape(parsed));
    }

    [Fact]
    public void GivenLegalGroupsNestedToMaximumDepth_WhenRenderedAndReparsed_ThenTheRenderingStaysWithinTheLimit()
    {
        // Each level is OR(AND(previous, x), y): the previous OR needs one group, the AND and the outer OR need none.
        string where = "c/a = 1 AND c/b = 1 OR c/c = 1";
        for (int level = 2; level <= AqlParser.MaxNestingDepth + 1; level++)
        {
            where = $"({where}) AND c/b = {level} OR c/c = {level}";
        }

        AqlCondition parsed = Aql.Where(where);

        string rendered = parsed.ToString();

        rendered.ShouldBe(where);
        AqlParseResult reparsed = AqlParser.Parse("SELECT c FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o WHERE " + rendered);
        reparsed.Issues.ShouldBeEmpty(rendered);
        Shape(reparsed.Query.ShouldNotBeNull().Where.ShouldNotBeNull()).ShouldBe(Shape(parsed));
    }

    private static string Shape(AqlCondition condition) => condition switch
    {
        AqlAnd and => "and(" + string.Join(",", and.Operands.Select(Shape)) + ")",
        AqlOr or => "or(" + string.Join(",", or.Operands.Select(Shape)) + ")",
        AqlNot not => "not(" + Shape(not.Operand) + ")",
        _ => condition.ToString()!,
    };

    [Fact]
    public void GivenParenthesesAroundOr_WhenParsed_ThenGroupStaysNestedUnderAnd()
    {
        AqlAnd and = Aql.Where("o/a = 1 AND (o/b = 2 OR o/c = 3) AND o/d = 4").ShouldBeOfType<AqlAnd>();

        and.Operands.Length.ShouldBe(3);
        and.Operands[1].ShouldBeOfType<AqlOr>().Operands.Length.ShouldBe(2);
    }

    [Fact]
    public void GivenParenthesisedAndInsideAnd_WhenParsed_ThenGroupIsNotFlattened()
    {
        AqlAnd and = Aql.Where("(o/a = 1 AND o/b = 2) AND o/c = 3").ShouldBeOfType<AqlAnd>();

        and.Operands.Length.ShouldBe(2);
        and.Operands[0].ShouldBeOfType<AqlAnd>();
    }

    [Fact]
    public void GivenExistsAndNotExists_WhenParsed_ThenExistsWrapsIdentifiedPath()
    {
        AqlAnd and = Aql.Where("EXISTS o/data[at0001]/events[at0006] AND NOT EXISTS c/context/other_context").ShouldBeOfType<AqlAnd>();

        and.Operands[0].ShouldBeOfType<AqlExists>().Path.ToString().ShouldBe("o/data[at0001]/events[at0006]");
        and.Operands[1].ShouldBeOfType<AqlNot>().Operand.ShouldBeOfType<AqlExists>().Path.Variable.ShouldBe("c");
        and.ToString().ShouldBe("EXISTS o/data[at0001]/events[at0006] AND NOT EXISTS c/context/other_context");
    }

    [Fact]
    public void GivenLikeWithWildcards_WhenParsed_ThenPatternIsKeptVerbatim()
    {
        AqlLike like = Aql.Where("c/name/value LIKE 'Vital?signs*\\*'").ShouldBeOfType<AqlLike>();

        like.Pattern.ShouldBeOfType<AqlStringLiteral>().Value.ShouldBe("Vital?signs*\\*");
        like.Left.ToString().ShouldBe("c/name/value");
    }

    [Fact]
    public void GivenLikeWithParameter_WhenParsed_ThenPatternIsParameter()
    {
        Aql.Where("c/name/value like $namePattern").ShouldBeOfType<AqlLike>().Pattern.ShouldBeOfType<AqlParameter>();
    }

    [Fact]
    public void GivenMatchesWithMixedValues_WhenParsed_ThenValuesKeepOrderAndKind()
    {
        AqlMatches matches = Aql.Where("o/data/events/data/items/value/defining_code/code_string MATCHES {'at0037', $code, 12}")
            .ShouldBeOfType<AqlMatches>();

        matches.Values.Select(v => v.GetType()).ShouldBe([typeof(AqlStringLiteral), typeof(AqlParameter), typeof(AqlIntegerLiteral)]);
        matches.ToString().ShouldEndWith("code_string MATCHES {'at0037', $code, 12}");
    }

    [Fact]
    public void GivenConditionsAcrossLines_WhenParsed_ThenEachConditionHasItsPosition()
    {
        AqlQuery query = Aql.Parse("SELECT c FROM COMPOSITION c\nWHERE c/a = 1\n  AND c/b = 2");

        AqlAnd and = query.Where.ShouldBeOfType<AqlAnd>();
        and.Operands[0].Position.ShouldBe(new AqlPosition(2, 7));
        and.Operands[1].Position.ShouldBe(new AqlPosition(3, 7));
    }
}
