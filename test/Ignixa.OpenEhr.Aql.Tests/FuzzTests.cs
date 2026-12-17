// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// Seeded random inputs check the parser's contract on text no hand-written test anticipates: it returns, never
/// throws, and every result holds a query or issues but not both, with issue positions inside the text. Each test
/// runs its work on a pool thread under <see cref="Deadline"/>, so a hang or super-linear regression fails the test
/// rather than stalling the run. Until the legacy parser was retired, each input also ran through it and the results
/// were compared; the last such run, at oracle commit ea00221b1ab23ae5c460bd03fecac03a7001f19e67dbd8a77b056628dd81fbb2,
/// found no difference over these same seeds. The seeds and inputs are unchanged, so they stay reproducible.
/// </summary>
[SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Seeded Random makes fuzz inputs reproducible; nothing is security-sensitive.")]
public class FuzzTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);
    private static readonly string[] Fragments =
    [
        "SELECT", "FROM", "WHERE", "CONTAINS", "AND", "OR", "NOT", "EXISTS", "LIKE", "MATCHES", "ORDER", "BY",
        "DESC", "ASC", "LIMIT", "OFFSET", "DISTINCT", "AS", "TOP", "COUNT", "MIN", "MAX", "SUM", "NULL", "TRUE",
        "EHR", "COMPOSITION", "OBSERVATION", "VERSION", "e", "c", "o", "x", "ehr_id", "value", "name", "items",
        "at0001", "id3.1", "openEHR-EHR-OBSERVATION.blood_pressure.v1", "$p", "$", "'s'", "\"d\"", "'2024-01-01'",
        "'open", "1", "-2", "3.5", "99999999999999999999", "/", "[", "]", "(", ")", "{", "}", ",", "*", "=", "!=",
        "<", "<=", ">", ">=", "-", "--c\n", "\n", "\r", "#", "\\", ":", ".", "AVG", "LENGTH(", "ABS(", "SUBSTRING(",
        "CONCAT_WS(", "NOW()", "TERMINOLOGY(", "LATEST_VERSION", "ALL_VERSIONS", "VERSIONED_OBJECT", "FORWARD", "BACKWARD",
        "terminology://x", "http://snomed.info/id/1", "uid", "time_created",
    ];

    private static readonly string[] ValidQueries =
    [
        "SELECT e/ehr_id/value AS patient, COUNT(DISTINCT c) AS n FROM EHR e[ehr_id/value=$ehrId] CONTAINS COMPOSITION c[openEHR-EHR-COMPOSITION.encounter.v1]",
        "SELECT o/data[at0001]/events[at0006, 'any event']/data[at0003]/items[at0004 and name/value='Systolic']/value FROM OBSERVATION o WHERE o/a >= 1.5 OR NOT EXISTS o/b ORDER BY o/c DESC LIMIT 5 OFFSET 1",
        "SELECT c FROM EHR CONTAINS (COMPOSITION c CONTAINS OBSERVATION o) AND COMPOSITION d WHERE c/name/value LIKE 'a*' AND o/x MATCHES {'a', $b, -3}",
        "SELECT DISTINCT TOP 5 BACKWARD c/uid/value, LENGTH(c/name/value) AS n, NULL, 1.5 FROM EHR e CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c[uid/value=$u] CONTAINS OBSERVATION o WHERE ABS(o/x) > 2 AND o/y MATCHES {terminology://fhir.hl7.org/ValueSet/x} AND o/z MATCHES {TERMINOLOGY('expand', 'hl7.org/fhir/4.0', $url), 'a'}",
    ];

    [Fact]
    public Task GivenRandomTokenSequences_WhenParsed_ThenParserNeverThrowsAndResultIsConsistent() => WithinDeadline(() =>
    {
        Random random = new Random(20240611);
        for (int i = 0; i < 20_000; i++)
        {
            StringBuilder text = new StringBuilder();
            if (random.Next(2) == 0)
            {
                text.Append("SELECT ");
            }

            int length = random.Next(1, 40);
            for (int j = 0; j < length; j++)
            {
                text.Append(Fragments[random.Next(Fragments.Length)]).Append(random.Next(4) == 0 ? string.Empty : " ");
            }

            AssertContract(text.ToString());
        }
    });

    [Fact]
    public Task GivenValidQueriesWithRandomCharacterEdits_WhenParsed_ThenParserNeverThrowsAndResultIsConsistent() => WithinDeadline(() =>
    {
        Random random = new Random(7);
        foreach (string valid in ValidQueries)
        {
            AqlParser.Parse(valid).IsSuccess.ShouldBeTrue();
            for (int i = 0; i < 5_000; i++)
            {
                StringBuilder text = new StringBuilder(valid);
                int edits = random.Next(1, 4);
                for (int j = 0; j < edits && text.Length > 0; j++)
                {
                    int at = random.Next(text.Length);
                    char noise = (char)random.Next(0, 0x3000);
                    switch (random.Next(3))
                    {
                        case 0:
                            text.Remove(at, 1);
                            break;
                        case 1:
                            text.Insert(at, noise);
                            break;
                        default:
                            text[at] = noise;
                            break;
                    }
                }

                AssertContract(text.ToString());
            }
        }
    });

    [Fact]
    public Task GivenNearLimitInputNestedToMaximumDepthThroughout_WhenParsedRepeatedly_ThenEveryParseSucceedsWithinDeadline() => WithinDeadline(() =>
    {
        // Every OR operand reaches the maximum parenthesis depth and, inside it, the maximum predicate depth; the
        // FROM clause is a CONTAINS chain at maximum depth. The whole text sits just under MaxQueryLength.
        StringBuilder from = new StringBuilder("SELECT c FROM COMPOSITION c");
        for (int i = 0; i < AqlParser.MaxNestingDepth; i++)
        {
            from.Append(" CONTAINS SECTION s").Append(i).Append("[openEHR-EHR-SECTION.adhoc.v1]");
        }

        string operand = Repeat("(", AqlParser.MaxNestingDepth) + "c/a" + Repeat("[x/a", AqlParser.MaxNestingDepth)
            + Repeat("=1]", AqlParser.MaxNestingDepth) + " = 1" + Repeat(")", AqlParser.MaxNestingDepth);
        StringBuilder text = from.Append(" WHERE ").Append(operand);
        int operands = 1;
        while (text.Length + " OR ".Length + operand.Length <= AqlParser.MaxQueryLength)
        {
            text.Append(" OR ").Append(operand);
            operands++;
        }

        string query = text.ToString();
        query.Length.ShouldBeGreaterThan(AqlParser.MaxQueryLength - operand.Length - " OR ".Length);
        for (int i = 0; i < 20; i++)
        {
            AqlParseResult result = AqlParser.Parse(query);
            result.Issues.ShouldBeEmpty();
            result.Query.ShouldNotBeNull().Where.ShouldBeOfType<AqlOr>().Operands.Length.ShouldBe(operands);
        }
    });

    [Theory]
    [InlineData("(")]
    [InlineData("NOT ")]
    [InlineData("c/a[")]
    [InlineData("c/a[x/a")]
    [InlineData("((c/a = 1) AND ")]
    [InlineData("ABS(")]
    [InlineData("c/a MATCHES {")]
    public Task GivenNearLimitAdversarialRepetition_WhenParsed_ThenParserReturnsIssuesWithinDeadline(string unit) => WithinDeadline(() =>
    {
        const string Prefix = "SELECT c FROM COMPOSITION c WHERE ";
        string text = Prefix + Repeat(unit, (AqlParser.MaxQueryLength - Prefix.Length) / unit.Length);

        AssertContract(text);
        AqlParser.Parse(text).IsSuccess.ShouldBeFalse();
    });

    private static Task WithinDeadline(Action work) => Task.Run(work).WaitAsync(Deadline);

    private static string Repeat(string value, int count) => string.Concat(Enumerable.Repeat(value, count));

    private static void AssertContract(string text)
    {
        AqlParseResult result;
        try
        {
            result = AqlParser.Parse(text);
        }
        catch (Exception exception) when (exception is not ShouldAssertException)
        {
            throw new ShouldAssertException($"Parse threw {exception.GetType().Name} for: {text}", exception);
        }

        result.IsSuccess.ShouldBe(result.Issues.IsEmpty, text);
        if (result.Query is { } query)
        {
            // A parsed query always renders to text that parses back to the same rendering.
            string rendered = query.ToString();
            AqlParseResult reparsed = AqlParser.Parse(rendered);
            reparsed.Issues.ShouldBeEmpty(text);
            reparsed.Query.ShouldNotBeNull().ToString().ShouldBe(rendered, text);
            reparsed.Query.Features.SetEquals(query.Features).ShouldBeTrue(text);
        }

        int lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None).Length;
        foreach (AqlIssue issue in result.Issues)
        {
            issue.Position.Line.ShouldBeInRange(1, lines, text);
            issue.Position.Column.ShouldBeGreaterThanOrEqualTo(1, text);
            issue.Message.ShouldNotBeNullOrWhiteSpace(text);
        }
    }
}
