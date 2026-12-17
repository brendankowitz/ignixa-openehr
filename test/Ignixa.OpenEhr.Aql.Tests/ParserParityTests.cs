// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Reflection;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Parsing;

namespace Ignixa.OpenEhr.Aql.Tests;

public class ParserParityTests
{
    private const string Prefix = "SELECT c FROM COMPOSITION c WHERE c/a MATCHES {";

    [Theory]
    [InlineData("TRUE--note:x", 61)]
    [InlineData("FALSE--note:x", 62)]
    [InlineData("NULL--note:x", 61)]
    public void GivenCommentOnTheOnlyLine_WhenParsed_ThenClosingBraceIsPartOfTheComment(string item, int endColumn)
    {
        string text = Prefix + item + "}";
        AqlMatchesUri old = AqlParser.Parse(text).Query.ShouldNotBeNull().Where.ShouldBeOfType<AqlMatchesUri>();
        old.Uri.ShouldBe(item);

        AqlIssue issue = AqlGrammar.Parse(text).Issues.ShouldHaveSingleItem();
        issue.ShouldBe(new AqlIssue(AqlIssueKind.Syntax, "Expected '}', found end of query.", new AqlPosition(1, endColumn)));
    }

    // F18: a complete first value ends before '--', even if the entire run would be a valid URI.
    // The oracle can silently return a URI, or reject a following comma instead of parsing a list.
    [Fact]
    public void GivenBooleanFollowedByUriLikeComment_WhenParsed_ThenTheValueIsNotReinterpretedAsAUri()
    {
        const string Text = Prefix + "TRUE--note:x\n}";
        AqlMatches list = AqlGrammar.Parse(Text).Query.ShouldNotBeNull().Where.ShouldBeOfType<AqlMatches>();
        list.Values.ShouldHaveSingleItem().ShouldBeOfType<AqlBooleanLiteral>().Value.ShouldBeTrue();
    }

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
        string text = Prefix + value + "--note:x\r\n, $second}";
        AqlMatches list = AqlGrammar.Parse(text).Query.ShouldNotBeNull().Where.ShouldBeOfType<AqlMatches>();
        list.Values.Length.ShouldBe(2);
        list.Values[1].Position.ShouldBe(new AqlPosition(2, 3));
        list.ToString().ShouldBe(Aql.Where($"c/a MATCHES {{{value}, $second}}").ToString());
    }

    // A URI-like run without a complete value before '--'
    // gets fixed Syntax at its start, rather than an echoed prefix, parameter or numeric diagnostic.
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
        AqlIssue issue = AqlGrammar.Parse(Prefix + item + "\n}").Issues.ShouldHaveSingleItem();
        issue.ShouldBe(new AqlIssue(AqlIssueKind.Syntax,
            "A MATCHES URI is absolute: a scheme, ':', then text without whitespace or '}', with each '%' starting two hex digits.",
            new AqlPosition(1, Prefix.Length + 1)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-- no query\r\n \r")]
    [InlineData("SELECT '😀', \"a\\\"b\", 'a\\\\b', '\\*', '2024-02-29', TRUE, false, null, - 2.500, 0 FROM EHR")]
    [InlineData("seLEct distinct top 3 backward c/a AS x, SUM(c/a), count(*), AVG(c/b), MIN(c), MAX(c), COUNT(DISTINCT c) from composition c")]
    [InlineData("SELECT TOP 1 forward/a, backward FROM X forward CONTAINS Y backward")]
    [InlineData("SELECT TOP 1 backward FROM X backward")]
    [InlineData("SELECT e/ehr_id/value, c FROM EHR e[ehr_id/value=$id] CONTAINS (COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1] CONTAINS X) AND Y OR Z")]
    [InlineData("SELECT v FROM VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c[archetype_node_id='openEHR-EHR-COMPOSITION.encounter.v1']")]
    [InlineData("SELECT v FROM VERSION v[LATEST_VERSION/a = 1] CONTAINS COMPOSITION c[uid/value='abc']")]
    [InlineData("SELECT c[at0001, $n]/items[id3.1, 'x' AND a[x=1]/v>=2]/value FROM X c[$p]")]
    [InlineData("SELECT c/a[x=1 AND archetype_node_id=id3.1], c/b[archetype_node_id=at1 AND a=false] FROM X c")]
    [InlineData("SELECT c FROM X c WHERE c/a=c/b OR NOT (EXISTS c/b AND c/a LIKE 'x\\*') AND c/b!=$p ORDER BY c/a ASCENDING,c/b DESC LIMIT 6 OFFSET 0")]
    [InlineData("SELECT CONCAT_WS(',',c/a,SUBSTRING('abc',1,2)),NOW() FROM X c WHERE ABS(MOD(c/v,2))<=ROUND(3.4) AND c/x>LENGTH('s')")]
    [InlineData("SELECT c FROM X c WHERE c/a MATCHES {1, 'x', NULL, $1, -2} AND c/b MATCHES {TERMINOLOGY('a','b',$x),'c'} OR c MATCHES TERMINOLOGY('x','y','z')")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {a--b:x%20} AND c MATCHES {http://a--b/c}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1--note:/x\n} AND c MATCHES {$p--note/x\r}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {http://private%xx}")]
    [InlineData("SELECT x AS a,y AS a FROM X c CONTAINS EHR C WHERE z=foo ORDER BY w")]
    [InlineData("SELECT '😀'\r\nFROM X c\rWHERE c/a =\r\n  -- end")]
    [InlineData("SELECT a FROM X a WHERE a= -#")]
    [InlineData("SELECT a FROM X a WHERE a= -$")]
    [InlineData("SELECT a FROM X a WHERE a= -'unclosed")]
    [InlineData("SELECT a FROM X a WHERE a= -\r\n")]
    [InlineData("SELECT a FROM X a WHERE a= -1E+5#")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {a--b:c} AND a MATCHES {trueX--y:z}")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {--comment:\r\n'v'--next:/\r}")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {false--note/x\n}")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {private--note\n}")]
    [InlineData("SELECT a FROM X a WHERE a MATCHES {http://secret--x%zz}")]
    [InlineData("SELECT c FROM X c WHERE c LIKE 2#")]
    [InlineData("SELECT c FROM X c WHERE TRUE#")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1,unknown}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1,}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {1e2#}")]
    [InlineData("SELECT c FROM X c WHERE c MATCHES {TERMINOLOGY('x',1,#)}")]
    [InlineData("SELECT $p#")]
    [InlineData("SELECT unknown(#")]
    [InlineData("SELECT ABS()#")]
    [InlineData("SELECT ABS(1,)#")]
    [InlineData("SELECT MIN(DISTINCT#")]
    [InlineData("SELECT COUNT(DISTINCT *) FROM X")]
    [InlineData("SELECT TOP 4 c FROM X c LIMIT #")]
    [InlineData("SELECT c FROM X c OFFSET #")]
    [InlineData("SELECT c FROM X c LIMIT -1e3#")]
    [InlineData("SELECT 9223372036854775808#")]
    [InlineData("SELECT -1.23456789012345678901234567891#")]
    [InlineData("SELECT c/a[at1 AND archetype_node_id=$p AND #] FROM X c")]
    [InlineData("SELECT c/a[x=1 OR #] FROM X c")]
    [InlineData("SELECT c FROM X c[LATEST_VERSION]#")]
    [InlineData("SELECT c FROM VERSION c[at1]")]
    [InlineData("SELECT c FROM X c NOT CONTAINS #")]
    [InlineData("SELECT c FROM X c AND Y y WHERE #")]
    [MemberData(nameof(CnfCorpusTests.InlineQueries), MemberType = typeof(CnfCorpusTests))]
    public void GivenCompatibilityVector_WhenParsed_ThenResultsMatch(string text) => Compare(text);

    [Fact]
    public void GivenBoundaryInputs_WhenParsed_ThenResultsMatch()
    {
        const string Query = "SELECT c FROM X c";
        Compare(Query.PadRight(65_536));
        Compare(Query.PadRight(65_537));
        Compare("@" + new string('(', 65_536));
        Compare(Query + " WHERE " + Repeat("NOT ", 33) + "#");
        Compare(Query + " WHERE " + Repeat("ABS(", 32) + "ABS(#");
        Compare(Query + Repeat(" CONTAINS X", 32) + " CONTAINS #");
        Compare(Query + Repeat("[x", 32) + "[#");
        Compare(Query + " WHERE c MATCHES {" + Repeat("MATCHES{", 8000));
        Compare(Query + " WHERE " + string.Join(" OR ", Enumerable.Repeat("NOT c/a=1", 3000)));
        Compare(Prefix + string.Join(',', Enumerable.Repeat("1", 10000)) + "}");
        Compare("SELECT c" + Repeat("/x", 10000) + " FROM X c");
        foreach (int depth in new[] { 32, 33 })
        {
            Compare(Query + " WHERE " + Repeat("NOT (", 15) + Repeat("ABS(", depth - 30) + "c" + Repeat(")", depth - 30) + "=1" + Repeat(")", 15));
            Compare(Query + Repeat(" CONTAINS (X", 16) + Repeat(" CONTAINS Y", depth - 32) + Repeat(")", 16));
            Compare(Query + " WHERE " + Repeat("(", 32) + "c" + Repeat("[a", depth) + Repeat("=1]", depth) + "=1" + Repeat(")", 32));
        }
    }

    internal static AqlParseResult Compare(string text)
    {
        AqlParseResult expected = AqlParser.Parse(text);
        AqlParseResult actual = AqlGrammar.Parse(text);
        actual.IsSuccess.ShouldBe(expected.IsSuccess, text);
        actual.Issues.Length.ShouldBe(expected.Issues.Length, text);
        for (int i = 0; i < expected.Issues.Length; i++)
        {
            AqlIssue issue = actual.Issues[i];
            AqlIssue oracle = expected.Issues[i];
            (issue.Kind, issue.Message, issue.Position, issue.Construct).ShouldBe(
                (oracle.Kind, oracle.Message, oracle.Position, oracle.Construct), text);
        }

        if (expected.Query is { } query)
        {
            AqlQuery parsed = actual.Query.ShouldNotBeNull(text);
            parsed.ToString().ShouldBe(query.ToString(), text);
            parsed.Features.SetEquals(query.Features).ShouldBeTrue(text);
            CompareValue(query, parsed, text);
        }

        return actual;
    }

    // Rendering alone cannot distinguish node types, source positions or normalized literals.
    private static void CompareValue(object? expected, object? actual, string text)
    {
        if (expected?.GetType() != actual?.GetType())
        {
            throw new ShouldAssertException($"Different types: {expected?.GetType()} vs {actual?.GetType()} for {text}");
        }

        if (expected is AqlNode node)
        {
            foreach (PropertyInfo property in node.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (property.Name != nameof(AqlQuery.Features))
                {
                    CompareValue(property.GetValue(node), property.GetValue(actual), text);
                }
            }
        }
        else if (expected is IEnumerable items and not string)
        {
            object[] left = items.Cast<object>().ToArray();
            object[] right = ((IEnumerable)actual!).Cast<object>().ToArray();
            right.Length.ShouldBe(left.Length, text);
            for (int i = 0; i < left.Length; i++)
            {
                CompareValue(left[i], right[i], text);
            }
        }
        else if (!Equals(expected, actual))
        {
            throw new ShouldAssertException($"Different values: {expected} vs {actual} for {text}");
        }
    }

    private static string Repeat(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));
}
