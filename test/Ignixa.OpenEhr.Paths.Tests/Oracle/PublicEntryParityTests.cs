// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// Compares the public route, <see cref="ArchetypePath.Parse"/> (now the Superpower <see cref="ArchetypePathGrammar"/>),
/// with the legacy parser called directly: against the generated fixtures, and live over derived and seeded inputs.
/// Every public property, including spans and whole issue tuples, must match; no difference is approved.
/// </summary>
public sealed class PublicEntryParityTests
{
    private const int ReportedMismatches = 20;

    private static readonly Func<string, ArchetypePathParseResult> Legacy = ArchetypePathParser.Parse;
    private static readonly Func<string, ArchetypePathParseResult> Public = ArchetypePath.Parse;

    [Fact]
    public void GivenNamedVectors_WhenParsedByPublicEntry_ThenStructuresMatchFixtures() =>
        OracleCheck.NamedMismatches(Public).ShouldBeEmpty();

    [Fact]
    public void GivenCallerShapes_WhenParsedByPublicEntry_ThenStructuresMatchFixtures() =>
        OracleCheck.CallerMismatches(Public).ShouldBeEmpty();

    [Fact]
    public void GivenTemplateCorpus_WhenParsedByPublicEntry_ThenStructuresMatchFixtures() =>
        OracleCheck.TemplateMismatches(Public).ShouldBeEmpty();

    [Fact]
    public void GivenSuccessfulParse_WhenTextRead_ThenItIsTheInputInstance() =>
        OracleCheck.TextIdentityMismatches(PathVectors.Named.Select(vector => vector.Text).Concat(PathVectors.Callers), Public)
            .ShouldBeEmpty();

    // The shapes callers build from parsed paths: each segment on its own (by span), a child appended, and a
    // single-attribute absolute path.
    [Fact]
    public void GivenPathsDerivedFromCallerShapes_WhenParsedByLegacyAndPublicEntry_ThenStructuresMatch()
    {
        var derived = new List<string>();
        foreach (var text in PathVectors.Callers.Concat(PathVectors.Named.Select(vector => vector.Text)))
        {
            if (Legacy(text).Path is not { } path)
            {
                continue;
            }

            derived.Add(text + "/time");
            derived.Add(text + "/origin");
            foreach (var segment in path.Segments)
            {
                derived.Add(text.Substring(segment.Span.Start, segment.Span.Length));
                if (segment.Attribute is { } attribute)
                {
                    derived.Add("/" + attribute);
                }
            }
        }

        derived.Count.ShouldBeGreaterThan(1000);
        Mismatches(derived).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSeededInputs_WhenParsedByLegacyAndPublicEntry_ThenStructuresMatch()
    {
        var inputs = PathFuzz.Inputs(valid: 12_000, mutated: 16_000, arbitrary: 12_000, boundary: 2_000).ToList();
        inputs.Count.ShouldBe(42_000);

        // The corpus must exercise both outcomes in every category, and nearly every legacy diagnostic. The floors sit just
        // under the measured seed-17172025 counts (8,259 valid successes, 524 boundary successes, 97 diagnostic shapes).
        var outcomes = inputs.Select(input => (input.Category, Result: Legacy(input.Text))).ToList();
        foreach (var category in outcomes.GroupBy(row => row.Category))
        {
            category.Count(row => row.Result.IsSuccess).ShouldBeGreaterThan(0, category.Key);
            category.Count(row => !row.Result.IsSuccess).ShouldBeGreaterThan(0, category.Key);
        }

        outcomes.Where(row => row.Category == "valid").Count(row => row.Result.IsSuccess).ShouldBeGreaterThan(8_000);
        outcomes.Where(row => row.Category == "boundary").Count(row => row.Result.IsSuccess).ShouldBeGreaterThan(500);
        var diagnostics = outcomes.SelectMany(row => row.Result.Issues).Select(issue => (issue.Kind, Shape: Shape(issue.Message))).Distinct().ToList();
        diagnostics.Count.ShouldBeGreaterThanOrEqualTo(95, string.Join('\n', diagnostics));

        Mismatches(inputs.Select(input => input.Text)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenFixtures_WhenParsedByPublicEntryConcurrently_ThenEveryParseMatches()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
        {
            foreach (var mismatch in OracleCheck.NamedMismatches(Public).Concat(OracleCheck.CallerMismatches(Public)))
            {
                failures.Add(mismatch);
            }
        });

        failures.ShouldBeEmpty();
    }

    // Surrogates are compared as whole records, not through theory data: xUnit serializes theory data as UTF-8, which
    // replaces lone surrogates.
    [Fact]
    public void GivenSurrogatesAndUnicodeWhitespace_WhenParsedByLegacyAndPublicEntry_ThenStructuresMatch()
    {
        string[] texts =
        [
            "/a[\uD83D\uDE00]", "/a[\uDE00]", "/\uD83D", "/a\uD83D", "/a[at0001,'\uD83D']", "/a[at0001,'\uD83D", "/a[at0001,'\\\uD83D']",
            "/a[at0001\u2028and\u00A0name/value\u3000=\u0085'x']", "/a[at0001\u200Band id5]", "/a[\uFEFFat0001]", "/a[1\u00A0]",
            "/a[name/value\u2028]", "/a[name/value=\u00A0]", "/a[at0001,\u3000]", "/a[at0001 ,\uD83D]", "/a[at0001 \uD83D]",
            "/a[name/value\uD83D'x']", "/a[name/value=\uD83D'x']",
        ];

        Mismatches(texts).ShouldBeEmpty();
    }

    [Fact]
    public void GivenTextsAroundTheLengthCap_WhenParsedByPublicEntry_ThenOnlyTheLengthIsChecked()
    {
        var max = "/" + new string('a', ArchetypePath.MaxLength - 1);
        Public(max).Path.ShouldNotBeNull().Segments.ShouldHaveSingleItem().Span.ShouldBe(new ArchetypePathSpan(1, ArchetypePath.MaxLength - 1));

        // The limit is reported before any syntax: the overlong text here also ends with '/'.
        var over = new string('/', ArchetypePath.MaxLength + 7);
        Public(over).Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(
            ArchetypePathIssueKind.LimitExceeded, "A path can be at most 4096 characters long.", new ArchetypePathSpan(ArchetypePath.MaxLength, 7)));
    }

    // Groups, terms and segments are consumed by loops, not recursion: the longest flat inputs parse fully.
    [Fact]
    public void GivenMaximalFlatInputs_WhenParsedByPublicEntry_ThenEverySegmentAndPredicateIsKept()
    {
        const int Parents = (ArchetypePath.MaxLength - 2) / 3;
        var segments = string.Concat(Enumerable.Repeat("/..", Parents)) + "/a";
        Public(segments).Path.ShouldNotBeNull().Segments.Length.ShouldBe(Parents + 1);

        var spaced = "/a[" + new string(' ', ArchetypePath.MaxLength - 10) + "at0001]";
        spaced.Length.ShouldBe(ArchetypePath.MaxLength);
        Public(spaced).Path.ShouldNotBeNull().Segments[0].NodeId.ShouldNotBeNull().Span
            .ShouldBe(new ArchetypePathSpan(ArchetypePath.MaxLength - 7, 6));

        var quoted = "/a[at0001,'" + new string('q', ArchetypePath.MaxLength - 13) + "']";
        Public(quoted).Path.ShouldNotBeNull().Segments[0].Name.ShouldNotBeNull().Value.Length.ShouldBe(ArchetypePath.MaxLength - 13);

        // A long run of 'and' terms is read term by term; the second node id is the first conflict.
        var terms = "/a[at0001" + string.Concat(Enumerable.Repeat(" and at0002", (ArchetypePath.MaxLength - 10) / 11)) + "]";
        Mismatches([segments, spaced, quoted, terms]).ShouldBeEmpty();
        Public(terms).Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(
            ArchetypePathIssueKind.Conflict, "A segment can have only one node id.", new ArchetypePathSpan(14, 6)));
    }

    private static List<string> Mismatches(IEnumerable<string> texts)
    {
        var mismatches = new List<string>();
        var count = 0;
        foreach (var text in texts)
        {
            var expected = OracleCheck.Dump(text, Legacy);
            string actual;
            try
            {
                var result = Public(text);
                actual = ArchetypePathStructure.Canonical(text, result)
                    + (result.Path is { } path && !ReferenceEquals(path.Text, text) ? "\nText is a copy" : string.Empty);
            }
            catch (Exception exception)
            {
                actual = $"Threw {exception.GetType().FullName}";
            }

            if (expected != actual && ++count <= ReportedMismatches)
            {
                mismatches.Add($"{ArchetypePathStructure.Quote(text)}:\n  expected {expected}\n  actual   {actual}");
            }
        }

        if (count > ReportedMismatches)
        {
            mismatches.Add($"... {count} mismatches in total");
        }

        return mismatches;
    }

    // A message with its quoted excerpts removed, so diagnostics are counted by template.
    private static string Shape(string message)
    {
        var parts = message.Split('\'');
        return parts.Length < 3 ? message : string.Join("'", parts.Where((_, i) => i % 2 == 0));
    }
}
