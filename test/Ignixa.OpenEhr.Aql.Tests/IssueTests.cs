// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

public class IssueTests
{
    [Theory]
    [InlineData("SELECT TOP 10 c FROM COMPOSITION c", "TOP", 8)]
    [InlineData("SELECT SUM(o/x) FROM OBSERVATION o", "SUM() function", 8)]
    [InlineData("SELECT 'x' FROM COMPOSITION c", "non-path column", 8)]
    [InlineData("SELECT c FROM VERSION v CONTAINS COMPOSITION c", "VERSION containment", 15)]
    [InlineData("SELECT e FROM EHR e[system_id/value='node1']", "EHR predicate other than ehr_id/value", 20)]
    [InlineData("SELECT e FROM EHR e[ehr_id[at0001]/value='x']", "EHR predicate other than ehr_id/value", 20)]
    [InlineData("SELECT e FROM EHR e[ehr_id/value[at0001]='x']", "EHR predicate other than ehr_id/value", 20)]
    [InlineData("SELECT e FROM EHR e[EHR_ID/value='x']", "EHR predicate other than ehr_id/value", 20)]
    [InlineData("SELECT e FROM EHR e[ehr_id/value/x='x']", "EHR predicate other than ehr_id/value", 20)]
    [InlineData("SELECT e FROM EHR e[ehr_id='x']", "EHR predicate other than ehr_id/value", 20)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id[at0001]='openEHR-EHR-COMPOSITION.triage.v1']", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[ARCHETYPE_NODE_ID='openEHR-EHR-COMPOSITION.triage.v1']", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[at0001]", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c NOT CONTAINS OBSERVATION o", "NOT CONTAINS", 29)]
    [InlineData("SELECT c FROM COMPOSITION c AND COMPOSITION d", "multiple FROM roots", 15)]
    [InlineData("SELECT c FROM COMPOSITION c CONTAINS EHR e", "EHR below FROM root", 38)]
    [InlineData("SELECT o/items[at0001 or name/value='x'] FROM OBSERVATION o", "OR in predicate", 23)]
    [InlineData("SELECT o/items[at0001, snomed_ct::12345] FROM OBSERVATION o", "coded-term name predicate", 24)]
    [InlineData("SELECT o/items[name/value=Systolic] FROM OBSERVATION o", "path or unquoted value in predicate", 27)]
    [InlineData("SELECT o/items[archetype_node_id=Systolic] FROM OBSERVATION o", "path or unquoted value in predicate", 34)]
    [InlineData("SELECT o/items[archetype_node_id!=at0042] FROM OBSERVATION o", "path or unquoted value in predicate", 35)]
    [InlineData("SELECT o/items[at0001 and archetype_node_id=at0042] FROM OBSERVATION o", "multiple archetype node ids in predicate", 45)]
    [InlineData("SELECT o/items[archetype_node_id=at0001 and archetype_node_id=at0042] FROM OBSERVATION o", "multiple archetype node ids in predicate", 63)]
    [InlineData("SELECT o/items[at0001, 'x' and name/value='y' and archetype_node_id=at0042] FROM OBSERVATION o", "multiple archetype node ids in predicate", 69)]
    [InlineData("SELECT o/items[$node and archetype_node_id=at0042] FROM OBSERVATION o", "multiple archetype node ids in predicate", 44)]
    [InlineData("SELECT o/items[at0001 and archetype_node_id='at0042'] FROM OBSERVATION o", "multiple archetype node ids in predicate", 45)]
    [InlineData("SELECT o/items[at0001 and archetype_node_id=\"at0042\"] FROM OBSERVATION o", "multiple archetype node ids in predicate", 45)]
    [InlineData("SELECT o/items[at0001 and archetype_node_id=$other] FROM OBSERVATION o", "multiple archetype node ids in predicate", 45)]
    [InlineData("SELECT o/items[$node and archetype_node_id='at0042'] FROM OBSERVATION o", "multiple archetype node ids in predicate", 44)]
    [InlineData("SELECT o/items[$node and archetype_node_id=$other] FROM OBSERVATION o", "multiple archetype node ids in predicate", 44)]
    [InlineData("SELECT o/items[at0001 and name/value='x' and archetype_node_id=$other] FROM OBSERVATION o", "multiple archetype node ids in predicate", 64)]
    [InlineData("SELECT o/items[at0001, 'x' and name/value='y' and archetype_node_id='at0042'] FROM OBSERVATION o", "multiple archetype node ids in predicate", 69)]
    [InlineData("SELECT o/items[archetype_node_id='at0042' and archetype_node_id=at0001] FROM OBSERVATION o", "multiple archetype node ids in predicate", 65)]
    [InlineData("SELECT o/items[archetype_node_id=$p and archetype_node_id=at0001] FROM OBSERVATION o", "multiple archetype node ids in predicate", 59)]
    [InlineData("SELECT o/items[archetype_node_id='a' and archetype_node_id='b'] FROM OBSERVATION o", "multiple archetype node ids in predicate", 60)]
    [InlineData("SELECT o/items[archetype_node_id=$p and archetype_node_id=$q] FROM OBSERVATION o", "multiple archetype node ids in predicate", 59)]
    [InlineData("SELECT o/items[archetype_node_id=$p and archetype_node_id='x'] FROM OBSERVATION o", "multiple archetype node ids in predicate", 59)]
    [InlineData("SELECT o/items[name/value='n' and archetype_node_id='x' and archetype_node_id=at0001] FROM OBSERVATION o", "multiple archetype node ids in predicate", 79)]
    [InlineData("SELECT o/items[archetype_node_id='x' and name/value='n' and archetype_node_id=at0001] FROM OBSERVATION o", "multiple archetype node ids in predicate", 79)]
    [InlineData("SELECT o/items[archetype_node_id='a' and archetype_node_id=5 and archetype_node_id='b'] FROM OBSERVATION o", "multiple archetype node ids in predicate", 60)]
    [InlineData("SELECT o/items[archetype_node_id='x' and archetype_node_id=5] FROM OBSERVATION o", "multiple archetype node ids in predicate", 60)]
    [InlineData("SELECT o/items[archetype_node_id=5 and archetype_node_id='x'] FROM OBSERVATION o", "multiple archetype node ids in predicate", 58)]
    [InlineData("SELECT o/items[archetype_node_id=true and archetype_node_id=false] FROM OBSERVATION o", "multiple archetype node ids in predicate", 61)]
    [InlineData("SELECT o/items[archetype_node_id=5 and archetype_node_id=6] FROM OBSERVATION o", "multiple archetype node ids in predicate", 58)]
    [InlineData("SELECT o/items[archetype_node_id=5 and archetype_node_id=at0001] FROM OBSERVATION o", "multiple archetype node ids in predicate", 58)]
    [InlineData("SELECT o/items[archetype_node_id=5 and archetype_node_id=-6] FROM OBSERVATION o", "multiple archetype node ids in predicate", 58)]
    [InlineData("SELECT o/items[archetype_node_id=5 and archetype_node_id=1.5] FROM OBSERVATION o", "multiple archetype node ids in predicate", 58)]
    [InlineData("SELECT o/items[at0001 and archetype_node_id=5] FROM OBSERVATION o", "multiple archetype node ids in predicate", 45)]
    [InlineData("SELECT o/items[at0001 and archetype_node_id=true] FROM OBSERVATION o", "multiple archetype node ids in predicate", 45)]
    [InlineData("SELECT o/items[$node and archetype_node_id=1.5] FROM OBSERVATION o", "multiple archetype node ids in predicate", 44)]
    [InlineData("SELECT c FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o WHERE o/items[archetype_node_id='x' and archetype_node_id=at0001]/value = 1", "multiple archetype node ids in predicate", 125)]
    [InlineData("SELECT o/items[name/value='x' and archetype_node_id=Systolic] FROM OBSERVATION o", "path or unquoted value in predicate", 53)]
    [InlineData("SELECT o/items[name/value='x' and archetype_node_id!=at0042] FROM OBSERVATION o", "path or unquoted value in predicate", 54)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = NULL", "NULL literal", 41)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {http://snomed.info/id/12345}", "URI in MATCHES", 48)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {TERMINOLOGY('expand', 'hl7.org/fhir/4.0', 'url=x')}", "TERMINOLOGY() function", 48)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES TERMINOLOGY('expand', 'local', 'panel')", "TERMINOLOGY() function", 47)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id!='openEHR-EHR-COMPOSITION.triage.v1']", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id='at0001']", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id=at0001]", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[archetype_node_id='openEHR-EHR-COMPOSITION.triage.v1' and name/value='Triage']", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c[name/archetype_node_id='openEHR-EHR-COMPOSITION.triage.v1']", "class predicate other than archetype id", 28)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE LENGTH(c/name/value) > 3", "LENGTH() function", 35)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a > current_date()", "CURRENT_DATE() function", 41)]
    public void GivenUnsupportedConstruct_WhenParsed_ThenSingleUnsupportedIssueNamesConstructAndPosition(string text, string construct, int column)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe(construct);
        issue.Position.ShouldBe(new AqlPosition(1, column));
        issue.Message.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("", 1, "Expected SELECT, found end of query.")]
    [InlineData("SELECT c", 9, "Expected FROM, found end of query.")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/name/value = 'open", 50, "Unterminated string")]
    [InlineData("SELECT c # FROM COMPOSITION c", 10, "Unexpected character")]
    [InlineData("SELECT c FROM COMPOSITION c OFFSET 5", 29, "OFFSET requires a preceding LIMIT.")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 0", 35, "LIMIT takes an integer of at least 1")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET -1", 45, "OFFSET takes an integer of at least 0")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT -1", 35, "LIMIT takes an integer of at least 1")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET -e", 45, "OFFSET takes an integer of at least 0")]
    [InlineData("SELECT MIN(DISTINCT o/x) FROM OBSERVATION o", 12, "DISTINCT is only valid in COUNT.")]
    [InlineData("SELECT COUNT(DISTINCT *) FROM OBSERVATION o", 23, "'*' is only valid as COUNT(*).")]
    [InlineData("SELECT c FROM COMPOSITION c c", 29, "expected end of query")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE (c/a = 1", 43, "Expected ')'")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 99999999999999999999", 41, "out of range")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE 1 = c/a", 35, "Expected an identified path")]
    [InlineData("SELECT c AS from FROM COMPOSITION c", 13, "Expected an alias")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = $", 41, "Expected a parameter name")]
    [InlineData("SELECT c FROM COMPOSITION c[", 29, "Expected an archetype node id")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a", 38, "Expected a comparison operator")]
    public void GivenMalformedQuery_WhenParsed_ThenSingleSyntaxIssueHasPositionAndMessage(string text, int column, string message)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Position.ShouldBe(new AqlPosition(1, column));
        issue.Message.ShouldContain(message);
        issue.Construct.ShouldBeNull();
    }

    [Theory]
    [InlineData("SELECT o/items[archetype_node_id='at0042'] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=$p] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[name/value='x' and archetype_node_id='at0042'] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=5] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=true] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=-1.5] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[name/value='x' and archetype_node_id=5] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[at0001 and archetype_node_id!='at0042'] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[at0001 and archetype_node_id>5] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[at0001 and name/archetype_node_id='at0042'] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[at0001 and name/archetype_node_id=5 and name/archetype_node_id=6] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=5 and archetype_node_id!=6] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=5 and archetype_node_id>6] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=$p and archetype_node_id!='y'] FROM OBSERVATION o")]
    [InlineData("SELECT o/items[archetype_node_id=$p and name/archetype_node_id='y'] FROM OBSERVATION o")]
    public void GivenSingleNodeIdConstraintOrOrdinaryComparisons_WhenParsed_ThenNoSecondNodeIdIssueIsReported(string text)
    {
        Aql.Parse(text);
    }

    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = -0.00000000000000000000000000001", 41)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 0.12345678901234567890123456789", 41)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 7922816251426433759354395033.55", 41)]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 7922816251426433759354395033.6", 41)]
    [InlineData("SELECT o/items[x/a=0.00000000000000000000000000001] FROM OBSERVATION o", 20)]
    public void GivenRealLiteralThatDecimalCannotHoldExactly_WhenParsed_ThenUnsupportedIssueAtLiteralInsteadOfRounding(string text, int column)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe("real literal beyond decimal precision");
        issue.Position.ShouldBe(new AqlPosition(1, column));
    }

    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1e5", 41, "1e5")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1E5", 41, "1E5")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1e-5", 41, "1e-5")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1E+5", 41, "1E+5")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1.5e3", 41, "1.5e3")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = -2.5E-3", 41, "-2.5E-3")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a != -1e5", 42, "-1e5")]
    [InlineData("SELECT o/items[x/a=1e5] FROM OBSERVATION o", 20, "1e5")]
    [InlineData("SELECT o/items[at0001 and x/a=-1e+5] FROM OBSERVATION o", 31, "-1e+5")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {1, 2e3}", 51, "2e3")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {'x', -1.5e-3}", 53, "-1.5e-3")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 1e2", 35, "1e2")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET 1E1", 45, "1E1")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT -1e2", 35, "-1e2")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET -1e2", 45, "-1e2")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET -2.5E+3", 45, "-2.5E+3")]
    public void GivenExponentLiteral_WhenParsed_ThenUnsupportedIssueAtLiteralNamesExponentNotation(string text, int column, string literal)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe("exponent notation");
        issue.Position.ShouldBe(new AqlPosition(1, column));
        issue.Message.ShouldContain(literal);
    }

    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1e5 +", 41, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1e5+", 41, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = -1e5 +", 41, "exponent notation")]
    [InlineData("SELECT o/items[x/a=1e5 +] FROM OBSERVATION o", 20, "exponent notation")]
    [InlineData("SELECT o/items[x/a=-1e5 +] FROM OBSERVATION o", 20, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {1, 2e3 +}", 51, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {1, -2e3 ~}", 51, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 1e2 +", 35, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT -1e2 +", 35, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET 1e1 +", 45, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c LIMIT 10 OFFSET -1e1 ~", 45, "exponent notation")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 0.12345678901234567890123456789 ~", 41, "real literal beyond decimal precision")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = -0.12345678901234567890123456789 ~", 41, "real literal beyond decimal precision")]
    [InlineData("SELECT o/items[x/a=0.12345678901234567890123456789 ~] FROM OBSERVATION o", 20, "real literal beyond decimal precision")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {1, 0.12345678901234567890123456789 ~}", 51, "real literal beyond decimal precision")]
    public void GivenUnsupportedNumericLiteralFollowedByIllegalToken_WhenParsed_ThenTheLiteralIssueIsReportedNotTheLaterToken(string text, int column, string construct)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe(construct);
        issue.Position.ShouldBe(new AqlPosition(1, column));
    }

    [Fact]
    public void GivenExponentLiteralOnLaterLine_WhenParsed_ThenIssueIsAtItsLiteral()
    {
        AqlIssue issue = Aql.SingleIssue("SELECT c FROM COMPOSITION c\r\nWHERE c/a =\r\n    -1e-5");

        issue.Construct.ShouldBe("exponent notation");
        issue.Position.ShouldBe(new AqlPosition(3, 5));
    }

    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1e")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1e+")]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a = 1e-x")]
    public void GivenExponentMarkerWithoutDigits_WhenParsed_ThenItRemainsAnOrdinarySyntaxError(string text)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Position.ShouldBe(new AqlPosition(1, 42));
        issue.Message.ShouldContain("expected end of query");
    }

    [Fact]
    public void GivenErrorOnLaterLine_WhenParsed_ThenPositionIsOnThatLine()
    {
        AqlIssue issue = Aql.SingleIssue("SELECT c\r\nFROM COMPOSITION c\r\nWHERE c/a ~ 1");

        issue.Position.ShouldBe(new AqlPosition(3, 11));
    }

    [Fact]
    public void GivenDistinctInNonCountAggregateOnNextLine_WhenParsed_ThenIssueIsAtDistinct()
    {
        AqlIssue issue = Aql.SingleIssue("SELECT MIN(\n    DISTINCT o/x) FROM OBSERVATION o");

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Message.ShouldContain("DISTINCT is only valid in COUNT.");
        issue.Position.ShouldBe(new AqlPosition(2, 5));
    }

    [Fact]
    public void GivenVariableDefinedTwiceIgnoringCase_WhenParsed_ThenSemanticIssueAtSecondDefinition()
    {
        AqlIssue issue = Aql.SingleIssue("SELECT c FROM COMPOSITION c CONTAINS OBSERVATION C");

        issue.Kind.ShouldBe(AqlIssueKind.Semantic);
        issue.Position.ShouldBe(new AqlPosition(1, 38));
        issue.Message.ShouldContain("'C' is defined more than once");
    }

    [Theory]
    [InlineData("SELECT c/name/value AS x, c/uid/value AS x FROM COMPOSITION c", 1, 42)]
    [InlineData("SELECT c/name/value AS x, COUNT(c) AS x FROM COMPOSITION c", 1, 39)]
    [InlineData("SELECT DISTINCT c/name/value AS x,\r\n    c/uid/value  AS  x\r\nFROM COMPOSITION c", 2, 22)]
    public void GivenSelectAliasDefinedTwice_WhenParsed_ThenSemanticIssueAtSecondAliasNamesIt(string text, int line, int column)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Semantic);
        issue.Position.ShouldBe(new AqlPosition(line, column));
        issue.Message.ShouldBe("Alias 'x' is defined more than once in SELECT.");
    }

    [Fact]
    public void GivenSelectAliasDefinedThreeTimes_WhenParsed_ThenEveryRepeatIsReportedAtItsOwnAlias()
    {
        AqlParseResult result = AqlParser.Parse("SELECT c/a AS x, c/b AS x, c/d AS x FROM COMPOSITION c");

        result.Issues.Select(i => (i.Message, i.Position)).ShouldBe(
        [
            ("Alias 'x' is defined more than once in SELECT.", new AqlPosition(1, 25)),
            ("Alias 'x' is defined more than once in SELECT.", new AqlPosition(1, 35)),
        ]);
    }

    [Fact]
    public void GivenSelectAliasesDifferingOnlyByCase_WhenParsed_ThenTheyAreDistinct()
    {
        AqlQuery query = Aql.Parse("SELECT c/a AS x, c/b AS X FROM COMPOSITION c");

        query.Select.Columns.Select(column => column.Alias).ShouldBe(["x", "X"]);
    }

    [Fact]
    public void GivenRepeatedPathAndUnaliasedColumns_WhenParsed_ThenOnlyExplicitAliasesAreCompared()
    {
        Aql.Parse("SELECT c/a, c/a, c/a AS a, c/b FROM COMPOSITION c");
    }

    [Fact]
    public void GivenUndefinedVariableAndDuplicateAlias_WhenParsed_ThenBothAreReportedInSelectOrder()
    {
        AqlParseResult result = AqlParser.Parse("SELECT c/a AS x, q/b AS x FROM COMPOSITION c");

        result.Issues.Select(i => i.Message).ShouldBe(
        [
            "Variable 'q' is not defined in FROM.",
            "Alias 'x' is defined more than once in SELECT.",
        ]);
    }

    [Fact]
    public void GivenUndefinedVariablesInSeveralClauses_WhenParsed_ThenEveryUseIsReported()
    {
        AqlParseResult result = AqlParser.Parse(
            "SELECT x/a, COUNT(w/a) FROM COMPOSITION c WHERE c/b = y/b AND EXISTS v/c ORDER BY z/c");

        result.Query.ShouldBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.Issues.Select(i => (i.Kind, i.Message)).ShouldBe(
        [
            (AqlIssueKind.Semantic, "Variable 'x' is not defined in FROM."),
            (AqlIssueKind.Semantic, "Variable 'w' is not defined in FROM."),
            (AqlIssueKind.Semantic, "Variable 'y' is not defined in FROM."),
            (AqlIssueKind.Semantic, "Variable 'v' is not defined in FROM."),
            (AqlIssueKind.Semantic, "Variable 'z' is not defined in FROM."),
        ]);
    }

    [Fact]
    public void GivenVariableUsedWithDifferentCase_WhenParsed_ThenItResolves()
    {
        Aql.Parse("SELECT C/name/value FROM COMPOSITION c");
    }

    [Fact]
    public void GivenOrderByOnSelectAlias_WhenParsed_ThenAliasIsNotAVariable()
    {
        AqlIssue issue = Aql.SingleIssue("SELECT c/name/value AS title FROM COMPOSITION c ORDER BY title");

        issue.Kind.ShouldBe(AqlIssueKind.Semantic);
        issue.Message.ShouldBe("Variable 'title' is not defined in FROM.");
    }

    [Fact]
    public void GivenNullText_WhenParsed_ThenArgumentNullExceptionIsThrown()
    {
        Should.Throw<ArgumentNullException>(() => AqlParser.Parse(null!));
    }
}
