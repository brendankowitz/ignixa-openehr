// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ignixa.FhirPath.Parser;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Differential evidence for the published parser against the retired handwritten parser, whose outcomes survive in
/// <see cref="LegacyFhirPathFixture"/>: the recorded corpus and directed delta cases, classified through both entry
/// points, and a seeded fuzz stream pinned by snapshot. Every divergence must fall in an approved class
/// (<see cref="FhirPathDivergenceClassifier"/>); the per-class counts are written to the test output.
/// </summary>
public sealed class PublishedFhirPathDifferentialTests(ITestOutputHelper output)
{
    private const int FuzzSeed = 16016;
    private const int FuzzCount = 20_000;

    // SHA-256 over "start\tprintable text\toutcome\n" for every fuzz input, in stream order, through the production entry points.
    private const string FuzzSnapshotSha256 = "26595d509958d7428c20f12fca3374c38eb7c08f4f3d027b6eb3890f17ed2d00";

    // The frozen fixture (LF-normalized), the commit that recorded it, and the legacy source it was recorded from.
    private const string FixtureSha256 = "54c92236175790dc370789b2fbdd5c00d045f20a538354e63e140d8fa755cadd";
    private const string CutoverCommit = "6d2d65f0ba12c5ce760736e15d42330f8d147bf70a57c25c6bcee1b6e12628ca";
    private const string LegacySourceSha256 = "5f19ee0dea974b6a12af9d26d7f5760565d417e8a7c9435761c153f409c03cce";

    // Every refusal the production parser reports, with its position as {0}: fixed text, so no input is echoed.
    private static readonly string[] RefusalTemplates =
    [
        "the name at position {0} is a reserved FHIRPath keyword",
        "an occurrence has more than one ofType()/as() step at position {0}",
        "where() must follow an element name at position {0}",
        "the path ends with '.' at position {0}",
        "the function at position {0} is not supported (only ofType, as and where are)",
        "ofType() needs a type name at position {0}",
        "as() needs a type name at position {0}",
        "ofType() takes a single type name; expected ')' at position {0}",
        "as() takes a single type name; expected ')' at position {0}",
        "where() needs an element path at position {0}",
        "where() supports only path = 'literal'; expected '=' at position {0}",
        "where() supports only path = 'literal'; expected ')' at position {0}",
        "where() has more than 64 names in its path at position {0}",
        "where() compares with the 32-bit minimum integer, whose unsigned magnitude is not a FHIRPath integer literal, at position {0}",
        "where() compares with an integer outside the 32-bit range at position {0}",
        "where() compares with a decimal outside the supported range at position {0}",
        "where() compares with a string that escapes a UTF-16 surrogate pair at position {0}",
        "where() compares with a string that escapes a lone UTF-16 surrogate at position {0}",
        "the string literal ends inside an escape at position {0}",
        "unsupported escape at position {0}",
        "the string literal is not terminated at position {0}",
        "where() needs a single-quoted string or number at position {0}",
        "the path ends unexpectedly at position {0}",
        "unsupported construct at position {0}",
    ];

    private static readonly FhirPathDivergence[] Approved =
    [
        FhirPathDivergence.Reworded, FhirPathDivergence.Int32Overflow, FhirPathDivergence.Int32Minimum,
        FhirPathDivergence.DecimalOutOfRange, FhirPathDivergence.ReservedName, FhirPathDivergence.EscapedSurrogatePair,
        FhirPathDivergence.LoneEscapedSurrogate, FhirPathDivergence.WherePathBound,
    ];

    // The exact per-class counts over the corpus and directed cases; a behaviour change in either entry point moves one.
    private static readonly Dictionary<FhirPathDivergence, int> FixtureTally = new()
    {
        [FhirPathDivergence.Identical] = 2290, [FhirPathDivergence.Reworded] = 17, [FhirPathDivergence.Int32Overflow] = 5,
        [FhirPathDivergence.Int32Minimum] = 2, [FhirPathDivergence.DecimalOutOfRange] = 2, [FhirPathDivergence.ReservedName] = 30,
        [FhirPathDivergence.EscapedSurrogatePair] = 1, [FhirPathDivergence.LoneEscapedSurrogate] = 6, [FhirPathDivergence.WherePathBound] = 1,
    };

    public static TheoryData<string> Entries => [nameof(FhirPathOutcome.Candidate), nameof(FhirPathOutcome.Production)];

    /// <summary>
    /// The fixture is the only record of the retired parser, so it is pinned whole: its content hash, its provenance,
    /// its shape (each corpus scalar whole, then anchored where the mapping engine anchors it; then the directed and
    /// test inputs), one outcome per input, and prefix evidence exactly where a divergence offset was recorded.
    /// </summary>
    [Fact]
    public void GivenTheFrozenFixture_WhenLoaded_ThenItIsTheEvidenceRecordedFromTheRetiredParser()
    {
        LegacyFhirPathFixture.ContentSha256().ShouldBe(FixtureSha256, "the fixture is frozen: the parser that recorded it is retired");

        var fixture = LegacyFhirPathFixture.Load();
        fixture.Provenance.GeneratedFromCommit.ShouldBe(CutoverCommit);
        fixture.Provenance.LegacySource.ShouldBe(LegacyFhirPathFixture.LegacySourcePath);
        fixture.Provenance.LegacySourceSha256.ShouldBe(LegacySourceSha256);
        File.Exists(RepoRoot.Combine(LegacyFhirPathFixture.LegacySourcePath)).ShouldBeFalse("the legacy parser is retired; only its recorded outcomes remain");

        fixture.Cases.Select(@case => @case.Origin).Distinct()
            .ShouldBe([LegacyFhirPathFixture.CorpusOrigin, LegacyFhirPathFixture.DirectedOrigin, LegacyFhirPathFixture.TestOrigin]);
        fixture.Cases.CountBy(@case => @case.Origin).ShouldBe(
            [new(LegacyFhirPathFixture.CorpusOrigin, 2250), new(LegacyFhirPathFixture.DirectedOrigin, 104), new(LegacyFhirPathFixture.TestOrigin, 456)]);
        fixture.Cases.Where(@case => @case.Origin == LegacyFhirPathFixture.CorpusOrigin).Select(@case => (@case.Input, @case.Start))
            .ShouldBe(FhirPathCorpus.Inputs(CorpusScalars(fixture.Cases)));
        fixture.Cases.GroupBy(@case => (@case.Input, @case.Start))
            .Where(inputs => inputs.Select(@case => @case.Legacy).Distinct().Count() > 1)
            .Select(inputs => FhirPathOutcome.Printable(inputs.Key.Input))
            .ShouldBeEmpty();

        fixture.Cases.Count(@case => @case.DivergenceOffset is not null).ShouldBe(175);
        fixture.Cases
            .Where(@case => (@case.DivergenceOffset is null) != (@case.LegacyPrefixSteps is null))
            .Select(@case => FhirPathOutcome.Printable(@case.Input))
            .ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public void GivenTheFixture_WhenParsingThroughAnEntryPoint_ThenEveryDivergenceIsApprovedAndTheTallyIsExact(string entry)
    {
        var parse = Entry(entry);

        // The test-origin cases only back FhirPathOutcome.Recorded; they repeat inputs the named tests already pin.
        var cases = LegacyFhirPathFixture.Load().Cases.Where(@case => @case.Origin != LegacyFhirPathFixture.TestOrigin).ToList();
        var directed = new HashSet<FhirPathDivergence>();
        var tally = Tally(parse, cases.Select(@case =>
        {
            var divergence = FhirPathDivergenceClassifier.Classify(
                @case.Input, @case.Legacy, parse(@case.Input, @case.Start), @case.RecordedLegacyPrefix);
            if (@case.Origin == LegacyFhirPathFixture.DirectedOrigin)
            {
                directed.Add(divergence);
            }

            return (@case.Input, @case.Start, @case.Legacy, divergence);
        }));

        Report($"fixture via {entry} ({Routed(cases.Select(@case => (@case.Input, @case.Start)))} anchored at the chunk start, which Production reads through FhirPathSpec)", tally);
        tally.Unexpected.ShouldBeEmpty();
        Approved.ShouldBeSubsetOf(directed);
        tally.Counts.ShouldBe(FixtureTally, ignoreOrder: true);
    }

    /// <summary>
    /// Evidence over the seeded fuzz stream: every production outcome is deterministic, an acceptance carries chunks
    /// exactly when it was anchored, a refusal is one fixed template positioned inside the parsed text (so it never
    /// echoes input), each parse tokenizes at most twice (an empty text not at all), and the outcomes hash to the
    /// snapshot. The snapshot was recorded at the cutover commit, where the live legacy parser classified this same
    /// stream through both entry points with no unexpected divergence: Identical 16723, Reworded 2060, Int32Overflow
    /// 101, Int32Minimum 77, DecimalOutOfRange 64, ReservedName 829, EscapedSurrogatePair 58, LoneEscapedSurrogate 88
    /// (2134 accepted identically, 4603 anchored at the chunk start). Reproduce that comparison by checking out
    /// <see cref="CutoverCommit"/> and running <c>PublishedFhirPathDifferentialTests</c>; a change of the snapshot is a
    /// behaviour change.
    /// </summary>
    [Fact]
    public void GivenSeededFuzz_WhenParsingThroughProduction_ThenOutcomesAreFixedPositionedAndMatchTheSnapshot()
    {
        var tokenizer = FhirPathTokenizer.CreateWithTrivia();
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var refused = 0;
        foreach (var (text, start) in FuzzInputs())
        {
            var outcome = FhirPathOutcome.Production(text, start);
            FhirPathOutcome.Production(text, start).ShouldBe(outcome);
            if (outcome.Error is not { } error)
            {
                (outcome.Chunks is null).ShouldBe(start is null, FhirPathOutcome.Printable(text));
            }
            else
            {
                refused++;
                outcome.Chunks.ShouldBeNull();
                var position = FhirPathDivergenceClassifier.MessagePosition(error).ShouldNotBeNull(error);
                position.ShouldBeInRange(start ?? 0, text.Length, FhirPathOutcome.Printable(text));
                RefusalTemplates.ShouldContain(error.Replace($"position {position}", "position {0}", StringComparison.Ordinal));
            }

            var tokenizations = 0;
            PublishedFhirPathParser.ParseChunks(text, start ?? 0, source =>
            {
                tokenizations++;
                return tokenizer.TryTokenize(source);
            }, out _, out _);
            tokenizations.ShouldBeInRange(text.Length == 0 ? 0 : 1, text.Length == 0 ? 0 : 2, FhirPathOutcome.Printable(text));

            digest.AppendData(Encoding.UTF8.GetBytes($"{start?.ToString(CultureInfo.InvariantCulture) ?? "-"}\t{FhirPathOutcome.Printable(text)}\t{outcome}\n"));
        }

        var snapshot = Convert.ToHexStringLower(digest.GetHashAndReset());
        output.WriteLine($"fuzz seed={FuzzSeed} count={FuzzCount}: {refused} refused, snapshot {snapshot}");
        (FuzzCount - refused).ShouldBeGreaterThan(FuzzCount / 20, "the fuzz stream must exercise accepted paths, not only refusals");
        snapshot.ShouldBe(FuzzSnapshotSha256);
    }

    // The classifier is the oracle's judge; these show it rejects a candidate that fabricates, drops or misplaces.
    [Theory]
    [InlineData("a.b", null, "the name at position 2 is a reserved FHIRPath keyword", "a")]
    [InlineData("a.and", null, "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("a.as", null, "the name at position 2 is a reserved FHIRPath keyword", "a")]
    [InlineData("a.where(as='x')", null, "the name at position 8 is a reserved FHIRPath keyword", "a")]
    [InlineData("a.where(b=5)", null, "where() compares with an integer outside the 32-bit range at position 10", "a")]
    [InlineData("a.where(b=-2147483648)", null, "where() compares with an integer outside the 32-bit range at position 10", "a")]
    [InlineData("a.where(b=-2147483647)", null, "where() compares with the 32-bit minimum integer, whose unsigned magnitude is not a FHIRPath integer literal, at position 10", "a")]
    [InlineData("a.where(b=2147483648)", null, "where() compares with the 32-bit minimum integer, whose unsigned magnitude is not a FHIRPath integer literal, at position 10", "a")]
    [InlineData("a.where(b=1.5)", null, "where() compares with a decimal outside the supported range at position 10", "a")]
    [InlineData("a.where(b='\\u00e9')", null, "where() compares with a string that escapes a lone UTF-16 surrogate at position 11", "a")]
    [InlineData("a.where(b='\\u00e9')", null, "where() compares with a string that escapes a UTF-16 surrogate pair at position 11", "a")]
    [InlineData("a.where(b='\\uD83D\\uDE00')", null, "where() compares with a string that escapes a lone UTF-16 surrogate at position 11", "a")]
    [InlineData("a.where(b='\\uD800')", null, "where() compares with a string that escapes a UTF-16 surrogate pair at position 11", "a")]
    [InlineData("a.where(b='\\\\uD800')", null, "where() compares with a string that escapes a lone UTF-16 surrogate at position 12", "a")]
    [InlineData("a.", null, "the path ends with '.' at position 0", "a")]
    [InlineData("a.foo(x)", null, "the function at position 1 is not supported (only ofType, as and where are)", "a")]
    [InlineData("a.b", null, null, "a")]
    [InlineData("a.b", null, null, "a", "c")]
    [InlineData("a..b.and", null, "the name at position 5 is a reserved FHIRPath keyword", "a")]
    public void GivenATamperedCandidateOutcome_WhenClassifying_ThenItIsUnexpected(string text, int? start, string? error, params string[] steps)
    {
        var tampered = new FhirPathOutcome(start, error, steps, null);

        FhirPathDivergenceClassifier.Classify(text, FhirPathOutcome.Recorded(text, start), tampered, RecordedPrefix(text, start))
            .ShouldBe(FhirPathDivergence.Unexpected);
    }

    // Q1: the bound class needs an actual where( call followed by exactly 64 earlier names, so the bound message on
    // plain navigation, or one name early or late, is not approved even with the exact legacy prefix steps.
    [Theory]
    [InlineData("", 65, 65)]
    [InlineData("where", 65, 64)]
    [InlineData("where", 66, 66)]
    [InlineData("nowhere", 65, 65)]
    [InlineData("exists", 65, 65)]
    public void GivenTheBoundMessageAwayFromThe65thWhereName_WhenClassifying_ThenItIsUnexpected(string call, int names, int refusedName)
    {
        var path = string.Join(".", Enumerable.Repeat("b", names));
        var prefix = call.Length == 0 ? string.Empty : $"a.{call}(";
        var text = call.Length == 0 ? path : $"{prefix}{path}='x')";
        var position = prefix.Length + ((refusedName - 1) * 2);
        var legacy = FhirPathOutcome.Recorded(text);
        var tampered = new FhirPathOutcome(
            null,
            $"where() has more than 64 names in its path at position {position}",
            FhirPathOutcome.Recorded(text[..position]).Steps,
            null);

        FhirPathDivergenceClassifier.Classify(text, legacy, tampered, RecordedPrefix(text, null)).ShouldBe(FhirPathDivergence.Unexpected);
    }

    [Fact]
    public void GivenThe65thWhereName_WhenClassifying_ThenItIsTheBound()
    {
        var text = $"a.where({string.Join(".", Enumerable.Repeat("b", 65))}='x')";

        FhirPathDivergenceClassifier.Classify(text, FhirPathOutcome.Recorded(text), FhirPathOutcome.Candidate(text), RecordedPrefix(text, null))
            .ShouldBe(FhirPathDivergence.WherePathBound);
    }

    // Q2: after retirement the fixture offers legacy prefix steps only at the offset it recorded; a candidate that
    // moves its refusal, or a fixture whose recorded steps disagree, cannot be approved.
    [Fact]
    public void GivenRecordedPrefixEvidence_WhenTheCandidateRefusesElsewhereOrTheStepsDiffer_ThenItIsUnexpected()
    {
        const string text = "a.b.and";
        var legacy = FhirPathOutcome.Recorded(text);
        var candidate = new FhirPathOutcome(null, "the name at position 4 is a reserved FHIRPath keyword", ["a", "b"], null);
        static LegacyFhirPathFixture.Case Recorded(int offset, params string[] steps) =>
            new(LegacyFhirPathFixture.DirectedOrigin, text, null, null, ["a", "b", "and"], null, offset, steps);

        FhirPathDivergenceClassifier.Classify(text, legacy, candidate, Recorded(4, "a", "b").RecordedLegacyPrefix)
            .ShouldBe(FhirPathDivergence.ReservedName);
        FhirPathDivergenceClassifier.Classify(text, legacy, candidate, Recorded(2, "a").RecordedLegacyPrefix)
            .ShouldBe(FhirPathDivergence.Unexpected);
        FhirPathDivergenceClassifier.Classify(text, legacy, candidate, Recorded(4, "a").RecordedLegacyPrefix)
            .ShouldBe(FhirPathDivergence.Unexpected);
    }

    // The legacy steps completed before an offset, read from the recorded outcome of the text cut there.
    private static Func<int, IReadOnlyList<string>?> RecordedPrefix(string text, int? start) =>
        offset => FhirPathOutcome.Recorded(text[..offset], start).Steps;

    private static Func<string, int?, FhirPathOutcome> Entry(string entry) => entry switch
    {
        nameof(FhirPathOutcome.Candidate) => FhirPathOutcome.Candidate,
        nameof(FhirPathOutcome.Production) => FhirPathOutcome.Production,
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry, "unknown entry point"),
    };

    // How many inputs the Production entry reads through FhirPathSpec.Parse rather than the writer's whole-path parse.
    private static int Routed(IEnumerable<(string Text, int? Start)> inputs) =>
        inputs.Count(input => input.Start is { } start && FhirPathCorpus.ChunkStart(input.Text) == start);

    // The stream the oracle classified at the cutover, seeded from the recorded corpus scalars and directed texts so
    // later vendor changes do not move it.
    private static IEnumerable<(string Text, int? Start)> FuzzInputs()
    {
        var cases = LegacyFhirPathFixture.Load().Cases;
        var seeds = CorpusScalars(cases)
            .Where(scalar => scalar.Length <= 200 && (scalar.Contains('.', StringComparison.Ordinal) || scalar.Contains('(', StringComparison.Ordinal)))
            .Concat(cases.Where(@case => @case.Origin == LegacyFhirPathFixture.DirectedOrigin).Select(@case => @case.Input))
            .ToList();
        return FhirPathCorpus.Fuzz(FuzzSeed, FuzzCount, seeds);
    }

    // The distinct vendored corpus scalars as recorded, in ordinal order: each one's whole-path case.
    private static IEnumerable<string> CorpusScalars(IEnumerable<LegacyFhirPathFixture.Case> cases) =>
        cases.Where(@case => @case.Origin == LegacyFhirPathFixture.CorpusOrigin && @case.Start is null).Select(@case => @case.Input);

    private static DivergenceTally Tally(
        Func<string, int?, FhirPathOutcome> parse, IEnumerable<(string Text, int? Start, FhirPathOutcome Legacy, FhirPathDivergence Divergence)> results)
    {
        var tally = new DivergenceTally();
        foreach (var (text, start, legacy, divergence) in results)
        {
            tally.Counts[divergence] = tally.Counts.GetValueOrDefault(divergence) + 1;
            if (divergence == FhirPathDivergence.Identical && legacy.Error is null)
            {
                tally.Accepted++;
            }

            if (divergence == FhirPathDivergence.Unexpected)
            {
                tally.Unexpected.Add($"start={start?.ToString() ?? "-"} text={FhirPathOutcome.Printable(text)}\n  legacy:    {legacy}\n  candidate: {parse(text, start)}");
            }
        }

        return tally;
    }

    private void Report(string source, DivergenceTally tally)
    {
        output.WriteLine($"{source}: {tally.Counts.Values.Sum()} inputs, {tally.Accepted} accepted identically");
        foreach (var (divergence, count) in tally.Counts.OrderBy(pair => pair.Key))
        {
            output.WriteLine($"  {divergence}: {count}");
        }

        foreach (var unexpected in tally.Unexpected.Take(25))
        {
            output.WriteLine(unexpected);
        }
    }

    private sealed class DivergenceTally
    {
        public Dictionary<FhirPathDivergence, int> Counts { get; } = [];

        public List<string> Unexpected { get; } = [];

        public int Accepted { get; set; }
    }
}
