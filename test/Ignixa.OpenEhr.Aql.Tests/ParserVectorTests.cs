// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// Deterministic vectors for <see cref="AqlParser.Parse"/>. Their expectations were captured from the legacy
/// hand-written parser at oracle commit ea00221b1ab23ae5c460bd03fecac03a7001f19e67dbd8a77b056628dd81fbb2, where the
/// Superpower grammar was checked against it: 103 differential tests, including 40,000 seeded inputs, found no
/// difference except the comment-boundary cases pinned below. These retained vectors pin rendering and
/// diagnostic outcomes; they do not repeat the structural comparison.
/// </summary>
public class ParserVectorTests
{
    private const string Prefix = "SELECT c FROM COMPOSITION c WHERE c/a MATCHES {";
    private const string UriMessage =
        "A MATCHES URI is absolute: a scheme, ':', then text without whitespace or '}', with each '%' starting two hex digits.";

    // F18 (old -> new). The legacy parser kept "TRUE--note:x}" whole as a URI item. A "--" after a complete value now
    // starts a comment, so on one line it swallows the closing brace.
    [Theory]
    [InlineData("TRUE--note:x", 61)]
    [InlineData("FALSE--note:x", 62)]
    [InlineData("NULL--note:x", 61)]
    public void GivenCommentOnTheOnlyLine_WhenParsed_ThenClosingBraceIsPartOfTheComment(string item, int endColumn)
    {
        AqlIssue issue = AqlParser.Parse(Prefix + item + "}").Issues.ShouldHaveSingleItem();

        issue.ShouldBe(new AqlIssue(AqlIssueKind.Syntax, "Expected '}', found end of query.", new AqlPosition(1, endColumn)));
    }

    // F18: a complete first value ends before '--', even if the entire run would be a valid URI (TRUE--note:x has the
    // scheme TRUE). The legacy parser silently returned a URI here.
    [Fact]
    public void GivenBooleanFollowedByUriLikeComment_WhenParsed_ThenTheValueIsNotReinterpretedAsAUri()
    {
        AqlMatches list = AqlParser.Parse(Prefix + "TRUE--note:x\n}").Query.ShouldNotBeNull().Where.ShouldBeOfType<AqlMatches>();

        list.Values.ShouldHaveSingleItem().ShouldBeOfType<AqlBooleanLiteral>().Value.ShouldBeTrue();
    }

    // F18: for TRUE/FALSE/NULL the legacy parser rejected the comma on the next line (it had read a URI); the other
    // values were never URIs and always read as a list. All of them are a list now.
    [Theory]
    [InlineData("true")]
    [InlineData("FaLsE")]
    [InlineData("NULL")]
    [InlineData("$0_x")]
    [InlineData("-9223372036854775808")]
    [InlineData("-1.50")]
    [InlineData("1")]
    [InlineData("'x:y'")]
    public void GivenCompleteValue_WhenCommentLooksLikeUri_ThenItRemainsAList(string value)
    {
        AqlMatches list = AqlParser.Parse(Prefix + value + "--note:x\r\n, $second}").Query.ShouldNotBeNull().Where.ShouldBeOfType<AqlMatches>();

        list.Values.Length.ShouldBe(2);
        list.Values[1].Position.ShouldBe(new AqlPosition(2, 3));
        list.ToString().ShouldBe(Aql.Where($"c/a MATCHES {{{value}, $second}}").ToString());
    }

    // F18: a URI-like run without a complete value before '--' gets fixed Syntax at its start. The legacy parser
    // echoed an identifier, or reported a parameter, number or exponent problem about the prefix.
    [Theory]
    [InlineData("private--note/path")]
    [InlineData("a--b:x%ZZ")]
    [InlineData("$--note:x")]
    [InlineData("1.--note:x")]
    [InlineData("1e3--note:x")]
    [InlineData("9223372036854775808--note/x")]
    [InlineData("0.00000000000000000000000000001--note:x")]
    public void GivenInvalidPrefix_WhenDoubleHyphenPrecedesUriPunctuation_ThenSyntaxDoesNotEchoText(string item)
    {
        AqlIssue issue = AqlParser.Parse(Prefix + item + "\n}").Issues.ShouldHaveSingleItem();

        issue.ShouldBe(new AqlIssue(AqlIssueKind.Syntax, UriMessage, new AqlPosition(1, Prefix.Length + 1)));
    }

    [Theory]
    [InlineData("", "Syntax 1:1 Expected SELECT, found end of query.")]
    [InlineData("-- no query\r\n \r", "Syntax 3:1 Expected SELECT, found end of query.")]
    [InlineData("SELECT '😀', \"a\\\"b\", 'a\\\\b', '\\*', '2024-02-29', TRUE, false, null, - 2.500, 0 FROM EHR", "ok: SELECT '😀', 'a\"b', 'a\\\\b', '\\\\*', '2024-02-29', true, false, NULL, -2.500, 0 FROM EHR")]
    [InlineData("seLEct distinct top 3 backward c/a AS x, SUM(c/a), count(*), AVG(c/b), MIN(c), MAX(c), COUNT(DISTINCT c) from composition c", "ok: SELECT DISTINCT TOP 3 BACKWARD c/a AS x, SUM(c/a), COUNT(*), AVG(c/b), MIN(c), MAX(c), COUNT(DISTINCT c) FROM COMPOSITION c")]
    [InlineData("SELECT TOP 1 forward/a, backward FROM X forward CONTAINS Y backward", "ok: SELECT TOP 1 forward/a, backward FROM X forward CONTAINS Y backward")]
    [InlineData("SELECT TOP 1 backward FROM X backward", "ok: SELECT TOP 1 backward FROM X backward")]
    [InlineData("SELECT e/ehr_id/value, c FROM EHR e[ehr_id/value=$id] CONTAINS (COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] CONTAINS X) AND Y OR Z", "ok: SELECT e/ehr_id/value, c FROM EHR e[ehr_id/value=$id] CONTAINS (COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] CONTAINS X) AND Y OR Z")]
    [InlineData("SELECT v FROM VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c[archetype_node_id='openEHR-EHR-COMPOSITION.encounter.v1']", "ok: SELECT v FROM VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]")]
    [InlineData("SELECT v FROM VERSION v[LATEST_VERSION/a = 1] CONTAINS COMPOSITION c[uid/value='abc']", "ok: SELECT v FROM VERSION v[LATEST_VERSION/a=1] CONTAINS COMPOSITION c[uid/value='abc']")]
    [InlineData("SELECT c[at0001, $n]/items[id3.1, 'x' AND a[x=1]/v>=2]/value FROM X c[$p]", "ok: SELECT c[at0001, $n]/items[id3.1, 'x' and a[x=1]/v>=2]/value FROM X c[$p]")]
    [InlineData("SELECT c/a[x=1 AND archetype_node_id=id3.1], c/b[archetype_node_id=at1 AND a=false] FROM X c", "ok: SELECT c/a[id3.1 and x=1], c/b[at1 and a=false] FROM X c")]
    [InlineData("SELECT c FROM X c WHERE c/a=c/b OR NOT (EXISTS c/b AND c/a LIKE 'x\\*') AND c/b!=$p ORDER BY c/a ASCENDING,c/b DESC LIMIT 6 OFFSET 0", "ok: SELECT c FROM X c WHERE c/a = c/b OR NOT (EXISTS c/b AND c/a LIKE 'x\\\\*') AND c/b != $p ORDER BY c/a ASC, c/b DESC LIMIT 6 OFFSET 0")]
    [InlineData("SELECT CONCAT_WS(',',c/a,SUBSTRING('abc',1,2)),NOW() FROM X c WHERE ABS(MOD(c/v,2))<=ROUND(3.4) AND c/x>LENGTH('s')", "ok: SELECT CONCAT_WS(',', c/a, SUBSTRING('abc', 1, 2)), NOW() FROM X c WHERE ABS(MOD(c/v, 2)) <= ROUND(3.4) AND c/x > LENGTH('s')")]
    [InlineData("SELECT c FROM X c WHERE c/a MATCHES {1, 'x', NULL, $1, -2} AND c/b MATCHES {TERMINOLOGY('a','b',$x),'c'} OR c MATCHES TERMINOLOGY('x','y','z')", "ok: SELECT c FROM X c WHERE c/a MATCHES {1, 'x', NULL, $1, -2} AND c/b MATCHES {TERMINOLOGY('a', 'b', $x), 'c'} OR c MATCHES {TERMINOLOGY('x', 'y', 'z')}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {a--b:x%20} AND c MATCHES {http://a--b/c}", "ok: SELECT c FROM X c WHERE c MATCHES {a--b:x%20} AND c MATCHES {http://a--b/c}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1--note:/x\n} AND c MATCHES {$p--note/x\r}", "ok: SELECT c FROM X c WHERE c MATCHES {1} AND c MATCHES {$p}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {http://private%xx}", "Syntax 1:36 " + UriMessage)]
    [InlineData("SELECT x AS a,y AS a FROM X c CONTAINS EHR C WHERE z=foo ORDER BY w", "Unsupported 1:40 [EHR below FROM root] EHR is supported only as the FROM root. ; Semantic 1:40 Variable 'C' is defined more than once. ; Semantic 1:8 Variable 'x' is not defined in FROM. ; Semantic 1:15 Variable 'y' is not defined in FROM. ; Semantic 1:20 Alias 'a' is defined more than once in SELECT. ; Semantic 1:52 Variable 'z' is not defined in FROM. ; Semantic 1:54 Variable 'foo' is not defined in FROM. ; Semantic 1:67 Variable 'w' is not defined in FROM.")]
    [InlineData("SELECT '😀'\r\nFROM X c\rWHERE c/a =\r\n  -- end", "Syntax 4:9 Expected a variable or identified path, found end of query.")]
    [InlineData("SELECT a FROM X a WHERE a= -#", "Syntax 1:29 Expected a number after '-', found 'Unexpected character '#'.'.")]
    [InlineData("SELECT a FROM X a WHERE a= -$", "Syntax 1:29 Expected a number after '-', found 'Expected a parameter name after '$'.'.")]
    [InlineData("SELECT a FROM X a WHERE a= -'unclosed", "Syntax 1:29 Expected a number after '-', found 'Unterminated string; strings end on the line they start.'.")]
    [InlineData("SELECT a FROM X a WHERE a= -\r\n", "Syntax 2:1 Expected a number after '-', found end of query.")]
    [InlineData("SELECT a FROM X a WHERE a= -1E+5#", "Unsupported 1:28 [exponent notation] Number -1E+5 uses exponent notation, which is not supported; write the value out in full.")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {a--b:c} AND a MATCHES {trueX--y:z}", "ok: SELECT a FROM X a WHERE a MATCHES {a--b:c} AND a MATCHES {trueX--y:z}")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {--comment:\r\n'v'--next:/\r}", "ok: SELECT a FROM X a WHERE a MATCHES {'v'}")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {false--note/x\n}", "ok: SELECT a FROM X a WHERE a MATCHES {false}")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {private--note\n}", "Syntax 1:36 Expected a literal, parameter, URI, or TERMINOLOGY() in MATCHES, found 'private'.")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {http://secret--x%zz}", "Syntax 1:36 " + UriMessage)]
    [InlineData("SELECT c FROM X c WHERE c LIKE 2#", "Syntax 1:33 Unexpected character '#'.")]
    [InlineData("SELECT c FROM X c WHERE TRUE#", "Syntax 1:25 Expected an identified path on the left of a condition, found 'TRUE'.")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1,unknown}", "Syntax 1:38 Expected a literal, parameter, or TERMINOLOGY() in MATCHES, found 'unknown'.")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1,}", "Syntax 1:38 Expected a literal, parameter, or TERMINOLOGY() in MATCHES, found '}'.")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1e2#}", "Unsupported 1:36 [exponent notation] Number 1e2 uses exponent notation, which is not supported; write the value out in full.")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {TERMINOLOGY('x',1,#)}", "Syntax 1:52 TERMINOLOGY arguments are strings or parameters, found '1'.")]
    [InlineData("SELECT $p#", "Unsupported 1:8 [parameter column] A parameter is not supported as a column; select a literal or path.")]
    [InlineData("SELECT unknown(#", "Unsupported 1:8 [UNKNOWN() function] UNKNOWN() is not supported here.")]
    [InlineData("SELECT ABS()#", "Syntax 1:8 ABS takes 1 argument(s), found 0.")]
    [InlineData("SELECT ABS(1,)#", "Syntax 1:14 Expected a function argument, found ')'.")]
    [InlineData("SELECT MIN(DISTINCT#", "Syntax 1:20 Unexpected character '#'.")]
    [InlineData("SELECT COUNT(DISTINCT *) FROM X", "Syntax 1:23 '*' is only valid as COUNT(*).")]
    [InlineData("SELECT TOP 4 c FROM X c LIMIT #", "Syntax 1:25 TOP cannot be combined with LIMIT; use one or the other.")]
    [InlineData("SELECT c FROM X c OFFSET #", "Syntax 1:19 OFFSET requires a preceding LIMIT.")]
    [InlineData("SELECT c FROM X c LIMIT -1e3#", "Unsupported 1:25 [exponent notation] Number -1e3 uses exponent notation, which is not supported; write the value out in full.")]
    [InlineData("SELECT 9223372036854775808#", "Syntax 1:8 Integer literal 9223372036854775808 is out of range.")]
    [InlineData("SELECT -1.23456789012345678901234567891#", "Unsupported 1:8 [real literal beyond decimal precision] Real literal -1.23456789012345678901234567891 has more precision than a decimal holds (28 fractional digits, 96-bit significand); it would be rounded.")]
    [InlineData("SELECT c/a[at1 AND archetype_node_id=$p AND #] FROM X c", "Unsupported 1:38 [multiple archetype node ids in predicate] A predicate may constrain the archetype node id only once.")]
    [InlineData("SELECT c/a[x=1 OR #] FROM X c", "Unsupported 1:16 [OR in predicate] OR is not supported inside a predicate.")]
    [InlineData("SELECT c FROM X c[LATEST_VERSION]#", "Unsupported 1:18 [class predicate other than archetype id] LATEST_VERSION applies only to VERSION.")]
    [InlineData("SELECT c FROM VERSION c[at1]", "Unsupported 1:24 [VERSION archetype predicate] VERSION takes LATEST_VERSION, ALL_VERSIONS, or a predicate on its own attributes, not an archetype id.")]
    [InlineData("SELECT c FROM X c NOT CONTAINS #", "Unsupported 1:19 [NOT CONTAINS] NOT CONTAINS is not supported.")]
    [InlineData("SELECT c FROM X c AND Y y WHERE #", "Unsupported 1:15 [multiple FROM roots] FROM has a single root class; combine classes beneath it with CONTAINS.")]
    public void GivenVector_WhenParsed_ThenOutcomeMatches(string text, string expected) =>
        Describe(AqlParser.Parse(text)).ShouldBe(expected);

    [Fact]
    public void GivenBoundaryInputs_WhenParsed_ThenOutcomesMatch()
    {
        const string Query = "SELECT c FROM X c";
        const string TooDeep = "Nesting exceeds the maximum depth of 32.";
        const string TooLong = "The query is 65537 characters long; the maximum is 65536.";

        Outcome(Query.PadRight(65_536)).ShouldBe("ok");
        Outcome(Query.PadRight(65_537)).ShouldBe("LimitExceeded 1:1 " + TooLong);
        Outcome("@" + new string('(', 65_536)).ShouldBe("LimitExceeded 1:1 " + TooLong);
        Outcome(Query + " WHERE " + Repeat("NOT ", 33) + "#").ShouldBe("LimitExceeded 1:153 " + TooDeep);
        Outcome(Query + " WHERE " + Repeat("ABS(", 32) + "ABS(#").ShouldBe("LimitExceeded 1:153 " + TooDeep);
        Outcome(Query + Repeat(" CONTAINS X", 32) + " CONTAINS #").ShouldBe("LimitExceeded 1:371 " + TooDeep);
        Outcome(Query + Repeat("[x", 32) + "[#").ShouldBe("LimitExceeded 1:82 " + TooDeep);
        Outcome(Query + " WHERE c MATCHES {" + Repeat("MATCHES{", 8000))
            .ShouldBe("Syntax 1:36 Expected a literal, parameter, URI, or TERMINOLOGY() in MATCHES, found 'MATCHES'.");

        // Flat sequences are not depth-limited.
        Outcome(Query + " WHERE " + string.Join(" OR ", Enumerable.Repeat("NOT c/a=1", 3000))).ShouldBe("ok");
        Outcome(Prefix + string.Join(',', Enumerable.Repeat("1", 10000)) + "}").ShouldBe("ok");
        Outcome("SELECT c" + Repeat("/x", 10000) + " FROM X c").ShouldBe("ok");
    }

    // Parentheses, NOT and function calls share one budget; CONTAINS has its own; predicates are counted apart.
    [Theory]
    [InlineData(32, "ok", "ok", "ok")]
    [InlineData(33, "LimitExceeded 1:108 Nesting exceeds the maximum depth of 32.", "LimitExceeded 1:211 Nesting exceeds the maximum depth of 32.", "LimitExceeded 1:122 Nesting exceeds the maximum depth of 32.")]
    public void GivenNestingAtAndPastTheLimit_WhenParsed_ThenOnlyPastItIsRefused(int depth, string mixed, string containment, string predicates)
    {
        const string Query = "SELECT c FROM X c";

        Outcome(Query + " WHERE " + Repeat("NOT (", 15) + Repeat("ABS(", depth - 30) + "c" + Repeat(")", depth - 30) + "=1" + Repeat(")", 15))
            .ShouldBe(mixed);
        Outcome(Query + Repeat(" CONTAINS (X", 16) + Repeat(" CONTAINS Y", depth - 32) + Repeat(")", 16))
            .ShouldBe(containment);
        Outcome(Query + " WHERE " + Repeat("(", 32) + "c" + Repeat("[a", depth) + Repeat("=1]", depth) + "=1" + Repeat(")", 32))
            .ShouldBe(predicates);
    }

    private static string Outcome(string text)
    {
        AqlParseResult result = AqlParser.Parse(text);
        return result.IsSuccess ? "ok" : Describe(result);
    }

    // Kind, position, construct and message of every issue, or the rendered query.
    private static string Describe(AqlParseResult result) => result.IsSuccess
        ? "ok: " + result.Query
        : string.Join(" ; ", result.Issues.Select(issue =>
            $"{issue.Kind} {issue.Position.Line}:{issue.Position.Column}{(issue.Construct is null ? string.Empty : $" [{issue.Construct}]")} {issue.Message}"));

    private static string Repeat(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));
}
