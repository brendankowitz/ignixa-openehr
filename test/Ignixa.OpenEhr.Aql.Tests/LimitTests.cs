// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

public class LimitTests
{
    private const string Prefix = "SELECT c FROM COMPOSITION c WHERE ";

    [Fact]
    public void GivenQueryLongerThanMaximum_WhenParsed_ThenLimitExceededAtStart()
    {
        string text = "SELECT c FROM COMPOSITION c" + new string(' ', AqlParser.MaxQueryLength);

        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
        issue.Position.ShouldBe(new AqlPosition(1, 1));
    }

    [Fact]
    public void GivenQueryOfExactlyMaximumLength_WhenParsed_ThenItParses()
    {
        string query = "SELECT c FROM COMPOSITION c";
        string text = query + new string(' ', AqlParser.MaxQueryLength - query.Length);

        Aql.Parse(text).From.Variable.ShouldBe("c");
    }

    [Fact]
    public void GivenQueryOfExactlyMaximumLengthPaddedWithWhitespace_WhenRenderedAndReparsed_ThenRoundTripIsStable()
    {
        string query = "SELECT c FROM COMPOSITION c";
        string text = query + new string(' ', AqlParser.MaxQueryLength - query.Length);

        string rendered = Aql.Parse(text).ToString();

        rendered.ShouldBe(query);
        Aql.Parse(rendered).ToString().ShouldBe(rendered);
    }

    /// <summary>
    /// Pins a refusal, not a goal: canonical rendering spaces out operators (<c>c/a=1</c> becomes <c>c/a = 1</c>), so a
    /// compact query accepted at the limit can render longer than the limit, and the parser then refuses its own
    /// rendering with <see cref="AqlIssueKind.LimitExceeded"/>. Callers that persist or re-submit rendered text must
    /// keep the original text or budget for the growth.
    /// </summary>
    [Fact]
    public void GivenCompactQueryOfExactlyMaximumLength_WhenRenderedAndReparsed_ThenRenderingExceedsTheLimitAndIsRefused()
    {
        const string Operand = "c/a=1";
        const string Separator = " OR ";
        StringBuilder text = new StringBuilder(Prefix).Append(Operand);
        while (text.Length + Separator.Length + Operand.Length <= AqlParser.MaxQueryLength)
        {
            text.Append(Separator).Append(Operand);
        }

        text.Append(' ', AqlParser.MaxQueryLength - text.Length);
        text.Length.ShouldBe(AqlParser.MaxQueryLength);

        string rendered = Aql.Parse(text.ToString()).ToString();

        rendered.Length.ShouldBeGreaterThan(AqlParser.MaxQueryLength);
        AqlIssue issue = Aql.SingleIssue(rendered);
        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
        issue.Position.ShouldBe(new AqlPosition(1, 1));
    }

    [Theory]
    [InlineData("(", "c/a = 1", ")")]
    [InlineData("NOT ", "c/a = 1", "")]
    public void GivenConditionNestedToMaximumDepth_WhenParsed_ThenItParses(string open, string inner, string close)
    {
        string text = Prefix + Repeat(open, AqlParser.MaxNestingDepth) + inner + Repeat(close, AqlParser.MaxNestingDepth);

        Aql.Parse(text).Where.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("(", "c/a = 1", ")")]
    [InlineData("NOT ", "c/a = 1", "")]
    public void GivenConditionNestedBeyondMaximumDepth_WhenParsed_ThenLimitExceededAtFirstExcessLevel(string open, string inner, string close)
    {
        int depth = AqlParser.MaxNestingDepth + 1;
        string text = Prefix + Repeat(open, depth) + inner + Repeat(close, depth);

        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
        issue.Position.ShouldBe(new AqlPosition(1, Prefix.Length + (AqlParser.MaxNestingDepth * open.Length) + 1));
    }

    [Fact]
    public void GivenParenthesesFillingTheWholeInput_WhenParsed_ThenLimitExceededWithoutStackOverflow()
    {
        string text = Prefix + new string('(', AqlParser.MaxQueryLength - Prefix.Length);

        Aql.SingleIssue(text).Kind.ShouldBe(AqlIssueKind.LimitExceeded);
    }

    /// <summary>
    /// Starts a one-level query on a thread whose whole stack is smaller than the runtime's minimum headroom, so the
    /// sufficient-stack check refuses at the first nesting token. The query is far below the depth cap and nothing
    /// is parsed deeper than that one level: the stack is never consumed, only found too small.
    /// </summary>
    [Fact]
    public void GivenTooLittleStackForNesting_WhenParsed_ThenFixedLimitExceededAtTheNestingToken()
    {
        const int TinyStackBytes = 64 * 1024;
        AqlParseResult? result = null;
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = AqlParser.Parse(Prefix + "(c/a = 1)");
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            },
            TinyStackBytes);

        thread.Start();
        thread.Join();

        failure.ShouldBeNull();
        result.ShouldNotBeNull().Query.ShouldBeNull();
        AqlIssue issue = result.Issues.ShouldHaveSingleItem();
        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
        issue.Message.ShouldBe("Nesting exceeds the available stack.");
        issue.Position.ShouldBe(new AqlPosition(1, Prefix.Length + 1));
    }

    [Fact]
    public void GivenPathPredicatesNestedToMaximumDepth_WhenParsed_ThenItParses()
    {
        string text = Prefix + "c/a" + Repeat("[x/a", AqlParser.MaxNestingDepth) + Repeat("=1]", AqlParser.MaxNestingDepth) + " = 1";

        Aql.Parse(text).Where.ShouldBeOfType<AqlComparison>();
    }

    [Fact]
    public void GivenPredicatedPathInsideMaximumParentheses_WhenParsed_ThenPredicateDoesNotCountAsParenthesisDepth()
    {
        string text = Prefix + Repeat("(", AqlParser.MaxNestingDepth) + "c/items[at0001] = 1" + Repeat(")", AqlParser.MaxNestingDepth);

        Aql.Parse(text).Where.ShouldNotBeNull();
    }

    [Fact]
    public void GivenNestedPathPredicatesBeyondMaximumDepth_WhenParsed_ThenLimitExceeded()
    {
        string text = "SELECT o/items" + Repeat("[x/a", AqlParser.MaxNestingDepth + 1) + Repeat("=1]", AqlParser.MaxNestingDepth + 1) + " FROM OBSERVATION o";

        Aql.SingleIssue(text).Kind.ShouldBe(AqlIssueKind.LimitExceeded);
    }

    [Fact]
    public void GivenFirstSegmentPredicatesNestedToMaximumDepth_WhenParsed_ThenItParses()
    {
        string text = "SELECT o/a" + Repeat("[a", AqlParser.MaxNestingDepth) + Repeat("/v=1]", AqlParser.MaxNestingDepth) + " FROM OBSERVATION o";

        Aql.Parse(text).Select.Columns.ShouldHaveSingleItem();
    }

    [Fact]
    public void GivenFirstSegmentPredicatesNestedBeyondMaximumDepth_WhenParsed_ThenLimitExceededAtFirstExcessBracket()
    {
        const string SelectPath = "SELECT o/a";
        int depth = AqlParser.MaxNestingDepth + 1;
        string text = SelectPath + Repeat("[a", depth) + Repeat("/v=1]", depth) + " FROM OBSERVATION o";

        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
        issue.Position.ShouldBe(new AqlPosition(1, SelectPath.Length + (AqlParser.MaxNestingDepth * 2) + 1));
    }

    [Fact]
    public void GivenContainsChainAtMaximumDepth_WhenParsed_ThenItParses()
    {
        AqlQuery query = Aql.Parse(ContainsChain(AqlParser.MaxNestingDepth));

        int depth = 0;
        for (AqlContainment? node = query.From.Contains; node is AqlClassExpression type; node = type.Contains)
        {
            depth++;
        }

        depth.ShouldBe(AqlParser.MaxNestingDepth);
    }

    [Fact]
    public void GivenContainsChainBeyondMaximumDepth_WhenParsed_ThenLimitExceeded()
    {
        Aql.SingleIssue(ContainsChain(AqlParser.MaxNestingDepth + 1)).Kind.ShouldBe(AqlIssueKind.LimitExceeded);
    }

    [Fact]
    public void GivenLongAndChain_WhenParsed_ThenOneFlatNodeHoldsEveryOperand()
    {
        const int Count = 3000;
        string text = Prefix + string.Join(" AND ", Enumerable.Range(0, Count).Select(i => $"c/a = {i}"));

        AqlAnd and = Aql.Parse(text).Where.ShouldBeOfType<AqlAnd>();

        and.Operands.Length.ShouldBe(Count);
        and.Operands.ShouldAllBe(o => o is AqlComparison);
        and.ToString().Length.ShouldBeGreaterThan(Count * 8);
    }

    [Fact]
    public void GivenLongOrChainOfNegations_WhenParsed_ThenDepthDoesNotAccumulate()
    {
        string text = Prefix + string.Join(" OR ", Enumerable.Range(0, 2000).Select(i => $"NOT (c/a = {i})"));

        Aql.Parse(text).Where.ShouldBeOfType<AqlOr>().Operands.Length.ShouldBe(2000);
    }

    [Fact]
    public void GivenLongPathAndColumnLists_WhenParsed_ThenTheyAreFlatArrays()
    {
        string path = "c/" + string.Join("/", Enumerable.Repeat("items[at0001]", 2000));
        string text = "SELECT " + string.Join(", ", Enumerable.Repeat(path, 2)) + " FROM COMPOSITION c";

        AqlQuery query = Aql.Parse(text);

        query.Select.Columns.Length.ShouldBe(2);
        query.Select.Columns[0].Expression.ShouldBeOfType<AqlIdentifiedPath>().Path!.Segments.Length.ShouldBe(2000);
    }

    private static string ContainsChain(int levels)
    {
        StringBuilder text = new StringBuilder("SELECT c FROM COMPOSITION c");
        for (int i = 0; i < levels; i++)
        {
            text.Append(" CONTAINS SECTION s").Append(i).Append("[openEHR-EHR-SECTION.adhoc.v1]");
        }

        return text.ToString();
    }

    private static string Repeat(string value, int count) => string.Concat(Enumerable.Repeat(value, count));
}
