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
/// Differential evidence for the published-parser candidate against the legacy handwritten parser, which stays an
/// independent oracle: the recorded corpus and delta cases, and a seeded fuzz stream. Every divergence must fall in an
/// approved class (<see cref="FhirPathDivergenceClassifier"/>); the per-class counts are written to the test output.
/// </summary>
public sealed class PublishedFhirPathDifferentialTests(ITestOutputHelper output)
{
    private const int FuzzSeed = 16016;
    private const int FuzzCount = 20_000;

    // SHA-256 over "start\tprintable text\toutcome\n" for every fuzz input, in stream order, through the production entry points.
    private const string FuzzSnapshotSha256 = "26595d509958d7428c20f12fca3374c38eb7c08f4f3d027b6eb3890f17ed2d00";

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

    // The exact delta cases: one or more per approved class, per reworded legacy message, and per refused widening,
    // alongside spellings both dialects accept. Each is recorded in the fixture with its live legacy outcome.
    private static readonly (string Text, int? Start)[] Directed =
    [
        ("a.where(b=2147483648)", null), ("a.where(b=-2147483648)", null), ("a.where(b=-2147483649)", null),
        ("a.where(b=-02147483648)", null), ("a.where(b=02147483648)", null),
        ("a.where(b=99999999999999999999999999999999).c", null), ("$resource.a.where(b=2147483648)", 10),
        ("a.where(b=100000000000000000000000000000.5)", null), ("a.where(b=-100000000000000000000000000000.5).c", null),
        ("a.and.b", null), ("a.or", null), ("xor.a", null), ("a.implies", null), ("a.div", null), ("a.mod", null),
        ("true", null), ("true.a", null), ("a.false", null), ("a.where(b.div='x')", null), ("a.where(true='x')", null),
        ("a.ofType(as)", null), ("a.as(in)", null), ("a.ofType(contains)", null), ("a.ofType(is)", null),
        ("a.ofType(FHIR.true)", null), ("$fhirRoot.and", 10), ("a.as(true)", null), ("a.as(FHIR.and)", null),
        ("impliesas(in)ofType(X.Y)", 7), ("$fhirRoot.ofType(FHIR.contains)", 10), ("or\u0663", null), ("a.where(or\u0663='x')", null),
        ("a.ofType(FHIR.is)", null), ("a.as(FHIR.contains)", null), ("a.ofType(FHIR.in)", null), ("a.as(FHIR.false)", null),
        ("a.where(b.true='x')", null), ("a.where(b.c.implies=1)", null), ("a.True.AND.And.FALSE", null),
        ("a.where(b='\\uD83D\\uDE00')", null), ("a.where(b='x\\udc00')", null), ("a.where(b='\\uDBFF')", null),
        ("a.where(b='\\uD800')", null), ("a.where(b='\\uD83Dx\\uDE00')", null), ("a.where(b='\\uDE00\\uD83D')", null),
        ("a.where(b='\\uD83D\\uD83D\\uDE00')", null), ("a.where(b='\\\\uD800')", null),
        ($"a.where({string.Join(".", Enumerable.Repeat("b", 65))}='x')", null),
        ($"a.where({string.Join(".", Enumerable.Repeat("b", 64))}='x')", null),
        ($"a.where({string.Join(".", Enumerable.Repeat("b", 63))}='x')", null),
        ($"{string.Join(".", Enumerable.Repeat("b", 65))}", null),
        ("a.ofType(X).as(Y).b", null), ("where(b='x').c", null), ("a.", null), ("a", 1), ("a.foo(x)", null),
        ("a.where(b='x", null), ("a.where(b='x\\", null), ("$resource.a.secret(x)", 10), ("a.where(b='x')", 14),
        ("a.where(b='x\\q')", null), ("a.where(b='\\u12')", null), ("a.where(b='\\u12G4')", null),
        ("a.where(b='l1\nl2\r\u2028\uffff\u0001')", null), ("a.where(b='\uD83D\uDE00')", null),
        ("a.where(b=1.5.2)", null), ("a.where(b=.5)", null), ("a.where(b=1..2)", null), ("a.where(b=-)", null),
        ("a.where(b=-'x')", null), ("a.where(b=--1)", null), ("a.where(b=- 1)", null), ("a.where(b=1 )", null),
        ("a.where(b=\u0661)", null), ("a.where(b=1\u0661)", null),
        ("a.`b`", null), ("a.ofType(FHIR.`Quantity`)", null), ("a .b", null), ("a.where(b\t='x')", null),
        ("a.where(b=\u00a0'x')", null), ("a.where(b=1L)", null), ("a.where(b=1e5)", null), ("a.where(b=1.)", null),
        ("a.where(b=+1)", null), ("a.where(b=1\u066300000000000000000000000000.5)", null), ("a.where(b=1.\u0663)", null),
        ("a.where(b='it''s')", null), ("a.where(b='it''')", null), ("a.ofType(X.Y)", null), ("a.ofType('X')", null),
        ("a.where(b='x' and c='y')", null), ("a.b#c", null), ("$this.a", null), ("a[0]", null), ("a/*c*/.b", null),
        ("in.is.as.contains", null), ("a.where(in.contains='x').where(is=1).as", null), ("a.as(FHIR.FHIR).FHIR", null),
        ("a.where(b='\\'\\\"\\`\\\\\\/\\f\\n\\r\\t\\uABCD\\u00e9')", null), ("a.where(  b.c  =  'x'  )", null),
        ("a.where(b=2147483647).where(c=-2147483647).where(d=007)", null), ("andx.orx.true_x.div1.modulo.falsey.FHIRx", null),
        ("a.where(b=79228162514264337593543950335.0).where(c=0.00000000000000000000000000000001)", null),
        ("$fhirRoot.as(Reference).identifier.where(system='urn:x').where(use=-01.50).value", 10),
    ];

    private static readonly FhirPathDivergence[] Approved =
    [
        FhirPathDivergence.Reworded, FhirPathDivergence.Int32Overflow, FhirPathDivergence.Int32Minimum,
        FhirPathDivergence.DecimalOutOfRange, FhirPathDivergence.ReservedName, FhirPathDivergence.EscapedSurrogatePair,
        FhirPathDivergence.LoneEscapedSurrogate, FhirPathDivergence.WherePathBound,
    ];

    // The exact per-class counts; a behaviour change in either entry point moves one of them.
    private static readonly Dictionary<FhirPathDivergence, int> FixtureTally = new()
    {
        [FhirPathDivergence.Identical] = 2290, [FhirPathDivergence.Reworded] = 17, [FhirPathDivergence.Int32Overflow] = 5,
        [FhirPathDivergence.Int32Minimum] = 2, [FhirPathDivergence.DecimalOutOfRange] = 2, [FhirPathDivergence.ReservedName] = 30,
        [FhirPathDivergence.EscapedSurrogatePair] = 1, [FhirPathDivergence.LoneEscapedSurrogate] = 6, [FhirPathDivergence.WherePathBound] = 1,
    };

    private static readonly Dictionary<FhirPathDivergence, int> FuzzTally = new()
    {
        [FhirPathDivergence.Identical] = 16723, [FhirPathDivergence.Reworded] = 2060, [FhirPathDivergence.Int32Overflow] = 101,
        [FhirPathDivergence.Int32Minimum] = 77, [FhirPathDivergence.DecimalOutOfRange] = 64, [FhirPathDivergence.ReservedName] = 829,
        [FhirPathDivergence.EscapedSurrogatePair] = 58, [FhirPathDivergence.LoneEscapedSurrogate] = 88,
    };

    public static TheoryData<string> Entries => [nameof(FhirPathOutcome.Candidate), nameof(FhirPathOutcome.Production)];

    [Fact]
    public void GivenTheFixture_WhenReplayingTheLegacyParser_ThenItRecordsEveryCurrentInputAndOutcome()
    {
        var inputs = FixtureInputs();
        if (Environment.GetEnvironmentVariable(LegacyFhirPathFixture.RegenerateVariable) == "1")
        {
            LegacyFhirPathFixture.Regenerate(inputs);
        }

        var fixture = LegacyFhirPathFixture.Load();

        fixture.Provenance.LegacySourceSha256.ShouldBe(
            LegacyFhirPathFixture.LegacySourceSha256(),
            $"the legacy parser changed; regenerate with {LegacyFhirPathFixture.RegenerateVariable}=1");
        fixture.Cases.Select(@case => (@case.Origin, @case.Input, @case.Start)).ShouldBe(inputs, "the corpus or the directed cases changed");
        fixture.Cases
            .Where(@case => !FhirPathOutcome.Legacy(@case.Input, @case.Start).Equals(@case.Legacy))
            .Select(@case => FhirPathOutcome.Printable(@case.Input))
            .ShouldBeEmpty();

        // Q2: the prefix evidence the classifier will rely on after retirement is what live legacy completes there.
        fixture.Cases.Count(@case => @case.DivergenceOffset is not null).ShouldBeGreaterThan(0);
        fixture.Cases
            .Where(@case => (@case.DivergenceOffset is null) != (@case.LegacyPrefixSteps is null)
                || (@case.DivergenceOffset is { } offset
                    && !FhirPathOutcome.Legacy(@case.Input[..offset], @case.Start).Steps.SequenceEqual(@case.LegacyPrefixSteps!)))
            .Select(@case => FhirPathOutcome.Printable(@case.Input))
            .ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public void GivenTheFixture_WhenParsingThroughAnEntryPoint_ThenEveryDivergenceIsApprovedAndTheTallyIsExact(string entry)
    {
        var parse = Entry(entry);
        var fixture = LegacyFhirPathFixture.Load();
        var directed = new HashSet<FhirPathDivergence>();
        var tally = Tally(parse, fixture.Cases.Select(@case =>
        {
            var divergence = FhirPathDivergenceClassifier.Classify(
                @case.Input, @case.Legacy, parse(@case.Input, @case.Start), @case.RecordedLegacyPrefix);
            if (@case.Origin == LegacyFhirPathFixture.DirectedOrigin)
            {
                directed.Add(divergence);
            }

            return (@case.Input, @case.Start, @case.Legacy, divergence);
        }));

        Report($"fixture via {entry} ({Routed(fixture.Cases.Select(@case => (@case.Input, @case.Start)))} anchored at the chunk start, which Production reads through FhirPathSpec)", tally);
        tally.Unexpected.ShouldBeEmpty();
        Approved.ShouldBeSubsetOf(directed);
        tally.Counts.ShouldBe(FixtureTally, ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public void GivenSeededFuzz_WhenParsingWithLegacyAndAnEntryPoint_ThenEveryDivergenceIsApprovedAndTheTallyIsExact(string entry)
    {
        var parse = Entry(entry);
        var tally = Tally(parse, FuzzInputs().Select(input =>
        {
            var legacy = FhirPathOutcome.Legacy(input.Text, input.Start);
            var outcome = parse(input.Text, input.Start);
            return (input.Text, input.Start, legacy, FhirPathDivergenceClassifier.Classify(input.Text, legacy, outcome, LiveLegacyPrefix(input.Text, input.Start)));
        }));

        Report($"fuzz seed={FuzzSeed} count={FuzzCount} via {entry} ({Routed(FuzzInputs())} anchored at the chunk start, which Production reads through FhirPathSpec)", tally);
        tally.Unexpected.ShouldBeEmpty();
        tally.Accepted.ShouldBeGreaterThan(FuzzCount / 20, "the fuzz stream must exercise accepted paths, not only refusals");
        tally.Counts.ShouldBe(FuzzTally, ignoreOrder: true);
    }

    /// <summary>
    /// Legacy-free evidence over the same fuzz stream: every production outcome is deterministic, an acceptance carries
    /// chunks exactly when it was anchored, a refusal is one fixed template positioned inside the parsed text (so it
    /// never echoes input), each parse tokenizes at most twice (an empty text not at all), and the outcomes hash to the snapshot recorded while the
    /// legacy oracle classified this stream. Reproduce the oracle comparison by checking out the cutover commit and
    /// running <c>PublishedFhirPathDifferentialTests</c>; a change of the snapshot is a behaviour change.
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

        FhirPathDivergenceClassifier.Classify(text, FhirPathOutcome.Legacy(text, start), tampered, LiveLegacyPrefix(text, start))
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
        var legacy = FhirPathOutcome.Legacy(text);
        var tampered = new FhirPathOutcome(
            null,
            $"where() has more than 64 names in its path at position {position}",
            FhirPathOutcome.Legacy(text[..position]).Steps,
            null);

        FhirPathDivergenceClassifier.Classify(text, legacy, tampered, LiveLegacyPrefix(text, null)).ShouldBe(FhirPathDivergence.Unexpected);
    }

    [Fact]
    public void GivenThe65thWhereName_WhenClassifying_ThenItIsTheBound()
    {
        var text = $"a.where({string.Join(".", Enumerable.Repeat("b", 65))}='x')";

        FhirPathDivergenceClassifier.Classify(text, FhirPathOutcome.Legacy(text), FhirPathOutcome.Candidate(text), LiveLegacyPrefix(text, null))
            .ShouldBe(FhirPathDivergence.WherePathBound);
    }

    // Q2: after retirement the fixture offers legacy prefix steps only at the offset it recorded; a candidate that
    // moves its refusal, or a fixture whose recorded steps disagree, cannot be approved.
    [Fact]
    public void GivenRecordedPrefixEvidence_WhenTheCandidateRefusesElsewhereOrTheStepsDiffer_ThenItIsUnexpected()
    {
        const string text = "a.b.and";
        var legacy = FhirPathOutcome.Legacy(text);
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

    private static Func<int, IReadOnlyList<string>?> LiveLegacyPrefix(string text, int? start) =>
        offset => FhirPathOutcome.Legacy(text[..offset], start).Steps;

    private static Func<string, int?, FhirPathOutcome> Entry(string entry) => entry switch
    {
        nameof(FhirPathOutcome.Candidate) => FhirPathOutcome.Candidate,
        nameof(FhirPathOutcome.Production) => FhirPathOutcome.Production,
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry, "unknown entry point"),
    };

    // How many inputs the Production entry reads through FhirPathSpec.Parse rather than the writer's whole-path parse.
    private static int Routed(IEnumerable<(string Text, int? Start)> inputs) =>
        inputs.Count(input => input.Start is { } start && FhirPathCorpus.ChunkStart(input.Text) == start);

    private static IEnumerable<(string Text, int? Start)> FuzzInputs()
    {
        var seeds = FhirPathCorpus.Scalars()
            .Where(scalar => scalar.Length <= 200 && (scalar.Contains('.', StringComparison.Ordinal) || scalar.Contains('(', StringComparison.Ordinal)))
            .Concat(Directed.Select(input => input.Text))
            .ToList();
        return FhirPathCorpus.Fuzz(FuzzSeed, FuzzCount, seeds);
    }

    private static List<(string Origin, string Text, int? Start)> FixtureInputs() =>
    [
        .. FhirPathCorpus.Inputs(FhirPathCorpus.Scalars()).Select(input => (LegacyFhirPathFixture.CorpusOrigin, input.Text, input.Start)),
        .. Directed.Select(input => (LegacyFhirPathFixture.DirectedOrigin, input.Text, input.Start)),
    ];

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
