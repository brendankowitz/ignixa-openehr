// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

public class ScientificLiteralTests
{
    [Theory]
    [InlineData("1e5", "100000.0")]
    [InlineData("1E+5", "100000.0")]
    [InlineData("1e-5", "0.00001")]
    [InlineData("-2.5E-3", "-0.0025")]
    [InlineData("-.5e+2", "-50.0")]
    [InlineData(".5E1", "5.0")]
    [InlineData("1e-28", "0.0000000000000000000000000001")]
    [InlineData("1000.000e-31", "0.0000000000000000000000000001")]
    [InlineData("9223372036854775808e0", "9223372036854775808.0")]
    [InlineData("79228162514264337593543950335000e-3", "79228162514264337593543950335.0")]
    [InlineData("-79228162514264337593543950335e0", "-79228162514264337593543950335.0")]
    [InlineData("79228162514264337593543950335e-28", "7.9228162514264337593543950335")]
    [InlineData("000.01000e000000000000000003", "10.0")]
    [InlineData("-0.000e+99999999999999999999999999", "0.0")]
    [InlineData(".0e-99999999999999999999999999", "0.0")]
    public void GivenExactlyRepresentableScientificLiteral_WhenParsed_ThenItIsAnExactRealUnderFrenchCulture(string text, string expected)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            var literal = Aql.Where($"c/a != {text}").ShouldBeOfType<AqlComparison>().Right.ShouldBeOfType<AqlRealLiteral>();

            literal.Value.ShouldBe(decimal.Parse(expected, CultureInfo.InvariantCulture));
            literal.ToString().ShouldBe(expected);
            Aql.Where($"c/a != {literal}").ShouldBeOfType<AqlComparison>().Right.ShouldBeOfType<AqlRealLiteral>()
                .Value.ShouldBe(literal.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("1e-29")]
    [InlineData("99999999999999999999999999999e-29")]
    [InlineData("79228162514264337593543950336e0")]
    [InlineData("79228162514264337593543950336e-28")]
    [InlineData("8e28")]
    [InlineData("1e29")]
    [InlineData("1e+2147483647")]
    [InlineData("1e-2147483648")]
    [InlineData("1e4294967296")]
    [InlineData("1e4294967298")]
    [InlineData("1e-4294967296")]
    [InlineData("15e-4294967297")]
    [InlineData("1e429496729600")]
    [InlineData("1e+99999999999999999999999999")]
    [InlineData("1e-99999999999999999999999999")]
    public void GivenInexactScientificLiteral_WhenParsed_ThenAFixedIssuePointsToItsStartNotTheLaterIllegalToken(string text)
    {
        AqlIssue issue = Aql.SingleIssue($"SELECT c FROM COMPOSITION c\r\nWHERE c/a =\r\n    -{text} #");

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe("scientific literal beyond decimal range or precision");
        issue.Message.ShouldBe("Scientific literal cannot be represented exactly as a decimal.");
        issue.Position.ShouldBe(new AqlPosition(3, 5));
    }

    [Theory]
    [InlineData("-1e+5", -100000)]
    [InlineData(".5e2", 50)]
    public void GivenScientificLiteralBeforeMatchesLineCommentWithUriPunctuation_WhenParsed_ThenTheCommentDoesNotBecomeAUri(string text, int expected)
    {
        var matches = Aql.Where($"c/a MATCHES {{{text}--note:x/y\r\n, $second}}").ShouldBeOfType<AqlMatches>();

        matches.Values.Length.ShouldBe(2);
        matches.Values[0].ShouldBeOfType<AqlRealLiteral>().Value.ShouldBe(expected);
        matches.Values[1].ShouldBeOfType<AqlParameter>().Position.ShouldBe(new AqlPosition(2, 3));
    }

    [Fact]
    public void GivenInexactScientificLiteralBeforeMatchesLineComment_WhenParsed_ThenTheNumericIssueWins()
    {
        AqlIssue issue = Aql.SingleIssue("SELECT c FROM X c WHERE c MATCHES {1e-29--note:x/y\n}");

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Message.ShouldBe("Scientific literal cannot be represented exactly as a decimal.");
        issue.Position.ShouldBe(new AqlPosition(1, 36));
    }

    [Fact]
    public void GivenScientificLiteralsInSelectAndPathPredicate_WhenParsed_ThenTheyRenderAsReals()
    {
        AqlQuery query = Aql.Parse("SELECT 1e5, o/items[at0001 and x/a=-1e+5] FROM OBSERVATION o");

        query.Select.Columns[0].Expression.ShouldBeOfType<AqlRealLiteral>().Value.ShouldBe(100000m);
        query.ToString().ShouldBe("SELECT 100000.0, o/items[at0001 and x/a=-100000.0] FROM OBSERVATION o");
    }

    [Theory]
    [InlineData(".5")]
    [InlineData("1.e2")]
    [InlineData(".5e")]
    [InlineData(".5e+")]
    [InlineData("+.5e2")]
    public void GivenUnacceptedMantissaOrIncompleteScientificSuffix_WhenParsed_ThenSyntaxIsRejected(string text) =>
        Aql.SingleIssue($"SELECT c FROM X c WHERE c = {text}").Kind.ShouldBe(AqlIssueKind.Syntax);
}
