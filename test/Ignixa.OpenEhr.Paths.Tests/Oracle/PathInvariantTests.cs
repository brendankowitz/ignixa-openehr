// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// Properties every <see cref="ArchetypePath.Parse"/> result must have, checked over the seeded corpus of
/// <see cref="PathFuzz"/> (same inputs on every run and machine). Exact structures are pinned by
/// <see cref="PathFixtureTests"/>; these hold for inputs no fixture covers. Also guards the length limit, the
/// conflict precedence and loop-not-recursion reading at the longest inputs.
/// </summary>
public sealed class PathInvariantTests
{
    private const int ReportedViolations = 20;

    // The longest message is a fixed template plus one excerpt of at most 128 code units (rule (e) bound).
    private const int MaxMessageLength = 256;

    [Fact]
    public void GivenSeededInputs_WhenParsed_ThenEveryResultKeepsThePublicInvariants()
    {
        var inputs = PathFuzz.Inputs(valid: 12_000, mutated: 16_000, arbitrary: 12_000, boundary: 2_000).ToList();
        inputs.Count.ShouldBe(42_000);

        // The corpus must exercise both outcomes in every category, and nearly every diagnostic. The floors sit just
        // under the seed-17172025 counts, identical for the legacy parser and the grammar at the cutover
        // (8,259 valid successes, 524 boundary successes, 97 diagnostic shapes).
        var outcomes = inputs.Select(input => (input.Category, Result: ArchetypePath.Parse(input.Text))).ToList();
        foreach (var category in outcomes.GroupBy(row => row.Category))
        {
            category.Count(row => row.Result.IsSuccess).ShouldBeGreaterThan(0, category.Key);
            category.Count(row => !row.Result.IsSuccess).ShouldBeGreaterThan(0, category.Key);
        }

        outcomes.Where(row => row.Category == "valid").Count(row => row.Result.IsSuccess).ShouldBeGreaterThan(8_000);
        outcomes.Where(row => row.Category == "boundary").Count(row => row.Result.IsSuccess).ShouldBeGreaterThan(500);
        var diagnostics = outcomes.SelectMany(row => row.Result.Issues).Select(issue => (issue.Kind, Shape: Shape(issue.Message))).Distinct().ToList();
        diagnostics.Count.ShouldBeGreaterThanOrEqualTo(95, string.Join('\n', diagnostics));

        Violations(inputs.Select(input => input.Text)).ShouldBeEmpty();
    }

    // The shapes callers build from parsed paths: each segment on its own (by span), a child appended, and a
    // single-attribute absolute path.
    [Fact]
    public void GivenPathsDerivedFromCallerShapes_WhenParsed_ThenEveryResultKeepsThePublicInvariants()
    {
        var derived = new List<string>();
        foreach (var text in PathVectors.Callers.Concat(PathVectors.Named.Select(vector => vector.Text)))
        {
            if (ArchetypePath.Parse(text).Path is not { } path)
            {
                continue;
            }

            derived.Add(text + "/time");
            derived.Add(text + "/origin");
            foreach (var segment in path.Segments)
            {
                derived.Add(Slice(text, segment.Span));
                if (segment.Attribute is { } attribute)
                {
                    derived.Add("/" + attribute);
                }
            }
        }

        derived.Count.ShouldBeGreaterThan(1000);
        Violations(derived).ShouldBeEmpty();
    }

    // Surrogates and Unicode whitespace are listed here, not as theory data: xUnit serializes theory data as UTF-8,
    // which replaces lone surrogates. Their exact results for the shapes callers hit are pinned by the named vectors.
    [Fact]
    public void GivenSurrogatesAndUnicodeWhitespace_WhenParsed_ThenEveryResultKeepsThePublicInvariants()
    {
        string[] texts =
        [
            "/a[\uD83D\uDE00]", "/a[\uDE00]", "/\uD83D", "/a\uD83D", "/a[at0001,'\uD83D']", "/a[at0001,'\uD83D", "/a[at0001,'\\\uD83D']",
            "/a[at0001\u2028and\u00A0name/value\u3000=\u0085'x']", "/a[at0001\u200Band id5]", "/a[\uFEFFat0001]", "/a[1\u00A0]",
            "/a[name/value\u2028]", "/a[name/value=\u00A0]", "/a[at0001,\u3000]", "/a[at0001 ,\uD83D]", "/a[at0001 \uD83D]",
            "/a[name/value\uD83D'x']", "/a[name/value=\uD83D'x']",
        ];

        Violations(texts).ShouldBeEmpty();
    }

    [Fact]
    public void GivenTextsAroundTheLengthCap_WhenParsed_ThenOnlyTheLengthIsChecked()
    {
        var max = "/" + new string('a', ArchetypePath.MaxLength - 1);
        ArchetypePath.Parse(max).Path.ShouldNotBeNull().Segments.ShouldHaveSingleItem().Span
            .ShouldBe(new ArchetypePathSpan(1, ArchetypePath.MaxLength - 1));

        // The limit is reported before any syntax: the overlong text here also ends with '/'.
        var over = new string('/', ArchetypePath.MaxLength + 7);
        ArchetypePath.Parse(over).Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(
            ArchetypePathIssueKind.LimitExceeded, "A path can be at most 4096 characters long.", new ArchetypePathSpan(ArchetypePath.MaxLength, 7)));
    }

    // Groups, terms and segments are consumed by loops, not recursion: the longest flat inputs parse fully.
    [Fact]
    public void GivenMaximalFlatInputs_WhenParsed_ThenEverySegmentAndPredicateIsKept()
    {
        const int Parents = (ArchetypePath.MaxLength - 2) / 3;
        var segments = string.Concat(Enumerable.Repeat("/..", Parents)) + "/a";
        ArchetypePath.Parse(segments).Path.ShouldNotBeNull().Segments.Length.ShouldBe(Parents + 1);

        var spaced = "/a[" + new string(' ', ArchetypePath.MaxLength - 10) + "at0001]";
        spaced.Length.ShouldBe(ArchetypePath.MaxLength);
        ArchetypePath.Parse(spaced).Path.ShouldNotBeNull().Segments[0].NodeId.ShouldNotBeNull().Span
            .ShouldBe(new ArchetypePathSpan(ArchetypePath.MaxLength - 7, 6));

        var quoted = "/a[at0001,'" + new string('q', ArchetypePath.MaxLength - 13) + "']";
        ArchetypePath.Parse(quoted).Path.ShouldNotBeNull().Segments[0].Name.ShouldNotBeNull().Value.Length
            .ShouldBe(ArchetypePath.MaxLength - 13);

        // A long run of 'and' terms is read term by term; the second node id is the first conflict.
        var terms = "/a[at0001" + string.Concat(Enumerable.Repeat(" and at0002", (ArchetypePath.MaxLength - 10) / 11)) + "]";
        ArchetypePath.Parse(terms).Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(
            ArchetypePathIssueKind.Conflict, "A segment can have only one node id.", new ArchetypePathSpan(14, 6)));

        Violations([segments, spaced, quoted, terms]).ShouldBeEmpty();
    }

    private static List<string> Violations(IEnumerable<string> texts)
    {
        var violations = new List<string>();
        var count = 0;
        foreach (var text in texts)
        {
            string? violation;
            try
            {
                violation = Violation(text, ArchetypePath.Parse(text));
            }
            catch (Exception exception)
            {
                violation = $"threw {exception.GetType().FullName}";
            }

            if (violation is not null && ++count <= ReportedViolations)
            {
                violations.Add($"{ArchetypePathStructure.Quote(text)}: {violation}");
            }
        }

        if (count > ReportedViolations)
        {
            violations.Add($"... {count} violations in total");
        }

        return violations;
    }

    // The first broken invariant of one result, or null.
    private static string? Violation(string text, ArchetypePathParseResult result)
    {
        if (ArchetypePathStructure.Canonical(text, result) != ArchetypePathStructure.Canonical(text, ArchetypePath.Parse(text)))
        {
            return "a second parse differs";
        }

        if (result.Path is not { } path)
        {
            if (result.Issues.Length != 1)
            {
                return $"{result.Issues.Length} issues";
            }

            var issue = result.Issues[0];
            if (issue.Message.Length is 0 or > MaxMessageLength)
            {
                return $"message length {issue.Message.Length}";
            }

            if ((text.Length > ArchetypePath.MaxLength) != (issue.Kind == ArchetypePathIssueKind.LimitExceeded))
            {
                return $"{issue.Kind} for length {text.Length}";
            }

            return issue.Kind == ArchetypePathIssueKind.LimitExceeded
                ? issue.Span == new ArchetypePathSpan(ArchetypePath.MaxLength, text.Length - ArchetypePath.MaxLength) ? null : $"limit span {issue.Span}"
                : Within(issue.Span, 0, text.Length) ? null : $"issue span {issue.Span} outside the text";
        }

        if (!ReferenceEquals(path.Text, text))
        {
            return "Text is a copy";
        }

        if (path.IsAbsolute != text.StartsWith('/', StringComparison.Ordinal) || path.IsRoot != (text == "/"))
        {
            return $"IsAbsolute {path.IsAbsolute}, IsRoot {path.IsRoot}";
        }

        var rebuilt = (path.IsAbsolute ? "/" : string.Empty) + string.Join('/', path.Segments.Select(segment => Slice(text, segment.Span)));
        if (!path.IsRoot && rebuilt != text)
        {
            return $"segment spans rebuild {ArchetypePathStructure.Quote(rebuilt)}";
        }

        foreach (var segment in path.Segments)
        {
            if (SegmentViolation(text, segment) is { } segmentViolation)
            {
                return $"segment {segment.Span}: {segmentViolation}";
            }
        }

        return null;
    }

    private static string? SegmentViolation(string text, ArchetypePathSegment segment)
    {
        var segmentText = Slice(text, segment.Span);
        if (segment.IsParent)
        {
            return segmentText == ".." && segment.Predicates.IsEmpty ? null : "parent step is not a bare '..'";
        }

        if (!segmentText.StartsWith(segment.Attribute, StringComparison.Ordinal))
        {
            return $"attribute {segment.Attribute} does not start the segment";
        }

        var end = segment.Span.Start + segment.Attribute.Length;
        foreach (var predicate in segment.Predicates)
        {
            if (!Within(predicate.Span, end, segment.Span.End))
            {
                return $"predicate span {predicate.Span} is out of order or outside the segment";
            }

            end = predicate.Span.End;
        }

        var kinds = segment.Predicates.Select(predicate => predicate.GetType()).ToList();
        if (kinds.Distinct().Count() != kinds.Count
            || segment.NodeId != segment.Predicates.OfType<NodeIdPredicate>().SingleOrDefault()
            || segment.Name != segment.Predicates.OfType<NameValuePredicate>().SingleOrDefault()
            || segment.Position != segment.Predicates.OfType<PositionPredicate>().SingleOrDefault()
            || (segment.Position is not null && segment.Predicates[^1] != segment.Position))
        {
            return "predicate kinds repeat, disagree with the typed accessors, or a position is not last";
        }

        if (segment.NodeId is { } nodeId && Slice(text, nodeId.Span) != nodeId.Value)
        {
            return $"node id {nodeId.Value} is not its span";
        }

        if (segment.Position is { } position
            && (position.Value < 1 || int.Parse(Slice(text, position.Span), NumberStyles.None, CultureInfo.InvariantCulture) != position.Value))
        {
            return $"position {position.Value} is not its span";
        }

        return segment.Name is { } name && name.Value.Length > name.Span.Length ? $"name {name.Span} is longer than its span" : null;
    }

    private static bool Within(ArchetypePathSpan span, int start, int end) => span.Start >= start && span.Length >= 0 && span.End <= end;

    private static string Slice(string text, ArchetypePathSpan span) => text.Substring(span.Start, span.Length);

    // A message with its quoted excerpts removed, so diagnostics are counted by template.
    private static string Shape(string message)
    {
        var parts = message.Split('\'');
        return parts.Length < 3 ? message : string.Join("'", parts.Where((_, i) => i % 2 == 0));
    }
}
