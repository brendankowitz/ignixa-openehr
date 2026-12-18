// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    // The exact delta cases: one or more per approved class, per reworded legacy message, and per refused widening,
    // alongside spellings both dialects accept. Each is recorded in the fixture with its live legacy outcome.
    private static readonly (string Text, int? Start)[] Directed =
    [
        ("a.where(b=2147483648)", null), ("a.where(b=-2147483648)", null), ("a.where(b=-2147483649)", null),
        ("a.where(b=99999999999999999999999999999999).c", null), ("$resource.a.where(b=2147483648)", 10),
        ("a.where(b=100000000000000000000000000000.5)", null), ("a.where(b=-100000000000000000000000000000.5).c", null),
        ("a.and.b", null), ("a.or", null), ("xor.a", null), ("a.implies", null), ("a.div", null), ("a.mod", null),
        ("true", null), ("true.a", null), ("a.false", null), ("a.where(b.div='x')", null), ("a.where(true='x')", null),
        ("a.ofType(as)", null), ("a.as(in)", null), ("a.ofType(contains)", null), ("a.ofType(is)", null),
        ("a.ofType(FHIR.true)", null), ("$fhirRoot.and", 10),
        ("a.where(b='\\uD83D\\uDE00')", null), ("a.where(b='x\\udc00')", null), ("a.where(b='\\uDBFF')", null),
        ($"a.where({string.Join(".", Enumerable.Repeat("b", 65))}='x')", null),
        ($"a.where({string.Join(".", Enumerable.Repeat("b", 64))}='x')", null),
        ("a.ofType(X).as(Y).b", null), ("where(b='x').c", null), ("a.", null), ("a", 1), ("a.foo(x)", null),
        ("a.where(b='x", null), ("a.where(b='x\\", null), ("$resource.a.secret(x)", 10), ("a.where(b='x')", 14),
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
        FhirPathDivergence.Reworded, FhirPathDivergence.Int32Overflow, FhirPathDivergence.DecimalOutOfRange,
        FhirPathDivergence.ReservedName, FhirPathDivergence.EscapedSurrogate, FhirPathDivergence.WherePathBound,
    ];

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
    }

    [Fact]
    public void GivenTheFixture_WhenParsingWithTheCandidate_ThenEveryDivergenceIsApproved()
    {
        var fixture = LegacyFhirPathFixture.Load();
        var directed = new HashSet<FhirPathDivergence>();
        var tally = Tally(fixture.Cases.Select(@case =>
        {
            var divergence = FhirPathDivergenceClassifier.Classify(@case.Input, @case.Legacy, FhirPathOutcome.Candidate(@case.Input, @case.Start));
            if (@case.Origin == LegacyFhirPathFixture.DirectedOrigin)
            {
                directed.Add(divergence);
            }

            return (@case.Input, @case.Start, @case.Legacy, divergence);
        }));

        Report("fixture", tally);
        tally.Unexpected.ShouldBeEmpty();
        Approved.ShouldBeSubsetOf(directed);
        tally.Counts[FhirPathDivergence.Identical].ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenSeededFuzz_WhenParsingWithBothParsers_ThenEveryDivergenceIsApproved()
    {
        var seeds = FhirPathCorpus.Scalars()
            .Where(scalar => scalar.Length <= 200 && (scalar.Contains('.', StringComparison.Ordinal) || scalar.Contains('(', StringComparison.Ordinal)))
            .Concat(Directed.Select(input => input.Text))
            .ToList();

        var tally = Tally(FhirPathCorpus.Fuzz(FuzzSeed, FuzzCount, seeds).Select(input =>
        {
            var legacy = FhirPathOutcome.Legacy(input.Text, input.Start);
            return (input.Text, input.Start, legacy, FhirPathDivergenceClassifier.Classify(input.Text, legacy, FhirPathOutcome.Candidate(input.Text, input.Start)));
        }));

        Report($"fuzz seed={FuzzSeed} count={FuzzCount}", tally);
        tally.Unexpected.ShouldBeEmpty();
        tally.Accepted.ShouldBeGreaterThan(FuzzCount / 20, "the fuzz stream must exercise accepted paths, not only refusals");
        foreach (var divergence in Approved.Except([FhirPathDivergence.WherePathBound]))
        {
            tally.Counts.GetValueOrDefault(divergence).ShouldBeGreaterThan(0, $"the fuzz stream never produced {divergence}");
        }
    }

    // The classifier is the oracle's judge; these show it rejects a candidate that fabricates, drops or misplaces.
    [Theory]
    [InlineData("a.b", null, "the name at position 2 is a reserved FHIRPath keyword", "a")]
    [InlineData("a.and", null, "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("a.where(b=5)", null, "where() compares with an integer outside the 32-bit range at position 10", "a")]
    [InlineData("a.where(b=1.5)", null, "where() compares with a decimal outside the supported range at position 10", "a")]
    [InlineData("a.where(b='\\u00e9')", null, "where() compares with a string that escapes a UTF-16 surrogate at position 11", "a")]
    [InlineData("a.", null, "the path ends with '.' at position 0", "a")]
    [InlineData("a.foo(x)", null, "the function at position 1 is not supported (only ofType, as and where are)", "a")]
    [InlineData("a.b", null, "the published FHIRPath parser reads the step at position 2 differently", "a")]
    [InlineData("a.b", null, null, "a")]
    [InlineData("a.b", null, null, "a", "c")]
    [InlineData("a..b.and", null, "the name at position 5 is a reserved FHIRPath keyword", "a")]
    public void GivenATamperedCandidateOutcome_WhenClassifying_ThenItIsUnexpected(string text, int? start, string? error, params string[] steps)
    {
        var tampered = new FhirPathOutcome(start, error, steps, null);

        FhirPathDivergenceClassifier.Classify(text, FhirPathOutcome.Legacy(text, start), tampered).ShouldBe(FhirPathDivergence.Unexpected);
    }

    private static List<(string Origin, string Text, int? Start)> FixtureInputs() =>
    [
        .. FhirPathCorpus.Inputs(FhirPathCorpus.Scalars()).Select(input => (LegacyFhirPathFixture.CorpusOrigin, input.Text, input.Start)),
        .. Directed.Select(input => (LegacyFhirPathFixture.DirectedOrigin, input.Text, input.Start)),
    ];

    private static DivergenceTally Tally(IEnumerable<(string Text, int? Start, FhirPathOutcome Legacy, FhirPathDivergence Divergence)> results)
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
                tally.Unexpected.Add($"start={start?.ToString() ?? "-"} text={FhirPathOutcome.Printable(text)}\n  legacy:    {legacy}\n  candidate: {FhirPathOutcome.Candidate(text, start)}");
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
