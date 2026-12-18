// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// Reads every EHRbase 2.39.0 FLAT and STRUCTURED composition readback (stack A: 46 triples, stack C: 12) through the
/// public formats with the case's web template and compares each result with EHRbase's canonical readback of the same
/// case (<c>vendor/ehrbase-oracle</c>, evidence, not specification). Every canonical difference must be classified by
/// exactly one rule of <c>Oracle/composition-differences.json</c>, every rule names a divergence documented in the Sdt
/// README, and read failures are never waived.
/// </summary>
public partial class CompositionOracleTests(ITestOutputHelper output)
{
    private const int MaxReported = 200;
    private const string ObservationCase = "minimal_observation_1.composition.json-c4d53373";

    private static readonly Lazy<CompositionComparison[]> Comparisons = new(() =>
    [
        .. CompositionOracleCases.LoadAll().SelectMany(oracleCase => new[]
        {
            CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Flat),
            CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Structured),
        }),
    ]);

    private static CompositionDifference[] AllDifferences => [.. Comparisons.Value.SelectMany(comparison => comparison.Differences)];

    [Theory]
    [InlineData(CompositionOracleCases.StackA, 72, 46, 26)]
    [InlineData(CompositionOracleCases.StackC, 15, 12, 3)]
    public void GivenAStackSummary_WhenListed_ThenItsTriplesAreExactlyTheCaseDirectoriesOnDiskAndTheRestWereRefusedOnCreate(string stack, int rows, int triples, int refused)
    {
        var summary = CompositionOracleCases.Rows(stack);
        var tripleRows = CompositionOracleCases.TripleRows(stack);

        summary.Count.ShouldBe(rows);
        tripleRows.Count.ShouldBe(triples);
        summary.Count(row => row["create"]!.GetValue<int>() != 204).ShouldBe(refused);
        tripleRows.ShouldAllBe(row => row["create"]!.GetValue<int>() == 204);
        tripleRows.Select(row => row["case"]!.GetValue<string>()).Order(StringComparer.Ordinal).ShouldBe(CompositionOracleCases.TripleDirectories(stack));
    }

    [Fact]
    public void GivenEveryTriple_WhenPairedWithItsOpt_ThenTheOptIsTheUploadedBytesAndTheTemplateIdIsTheRecordedOne()
    {
        var cases = CompositionOracleCases.LoadAll();

        cases.Count.ShouldBe(58);
        cases.Select(CompositionOracleCases.ProvenanceFailure).OfType<string>().ShouldBeEmpty();
        cases.Where(c => c.Stack == CompositionOracleCases.StackC).Select(c => c.OptFile).Distinct().Order(StringComparer.Ordinal).ShouldBe(
        [
            "cnf/valid_templates/minimal/cache_updated.opt",
            "cnf/valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt",
            "cnf/valid_templates/minimal/minimal_admin_updated.opt",
        ]);
    }

    [Fact]
    public void GivenATripleWithAnotherCasesOpt_WhenCheckedForProvenance_ThenTheFailureNamesBothMismatches()
    {
        var cases = CompositionOracleCases.Load(CompositionOracleCases.StackA);
        var observation = cases.First(c => c.Case == ObservationCase);
        var other = cases.First(c => c.TemplateId != observation.TemplateId);

        CompositionOracleCases.ProvenanceFailure(observation with { Sha256 = other.Sha256, TemplateId = other.TemplateId }).ShouldBe(
            $"A {ObservationCase}: '{observation.OptFile}' has SHA-256 {observation.Sha256}, the upload log recorded {other.Sha256}; "
            + $"generated templateId '{observation.TemplateId}', the upload log recorded template_id '{other.TemplateId}'");
    }

    [Fact]
    public void GivenEveryTriple_WhenBothWireDocumentsAreRead_ThenEveryCanonicalDifferenceIsClassifiedByExactlyOneRule()
    {
        var table = CompositionOracleRuleTable.Load();

        WriteCounts(table);
        var unclassified = AllDifferences.Where(difference => table.Classify(difference).Length != 1).ToArray();

        Comparisons.Value.Length.ShouldBe(116);
        unclassified.Length.ShouldBe(0, Report(table, unclassified));
    }

    [Fact]
    public void GivenEveryTriple_WhenBothWireDocumentsAreRead_ThenFlatAndStructuredDecodeToTheSameCompositionWithTheSameWarnings()
    {
        foreach (var pair in Comparisons.Value.Chunk(2))
        {
            pair[0].Format.ShouldBe(CompositionOracleFormat.Flat);
            pair[1].Format.ShouldBe(CompositionOracleFormat.Structured);
            JsonNode.DeepEquals(pair[0].Ours, pair[1].Ours).ShouldBeTrue(pair[0].Case.ToString());
            pair[1].Warnings.ShouldBe(pair[0].Warnings, pair[0].Case.ToString());
        }
    }

    [Fact]
    public void GivenTheRuleTable_WhenEveryTripleIsCompared_ThenEachRuleClassifiesExactlyItsPinnedCountPerStackAndFormat()
    {
        var table = CompositionOracleRuleTable.Load();
        var classified = AllDifferences.Select(difference => (Difference: difference, Rules: table.Classify(difference))).ToArray();

        foreach (var rule in table.Rules)
        {
            var actual = rule.ExpectedHits.Keys.ToDictionary(
                scope => scope,
                scope => classified.Count(entry => entry.Rules is [var only] && only == rule && CompositionOracleRule.Scope(entry.Difference.Comparison.Case.Stack, entry.Difference.Comparison.Format) == scope));
            actual.ShouldBe(rule.ExpectedHits, rule.Id);
            rule.ExpectedHits.Values.ShouldAllBe(hits => hits > 0, $"'{rule.Id}' pins a scope it classifies nothing in; stale scopes and rules must be removed");
        }
    }

    [Fact]
    public void GivenTheRuleTable_WhenRead_ThenEveryRuleIdIsABulletOfTheReadmeDivergencesSection()
    {
        var documented = ReadmeDivergenceIds();

        documented.ShouldBeUnique();
        CompositionOracleRuleTable.Load().Rules.Select(rule => rule.Id).Where(id => !documented.Contains(id)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("sdt-rm-version")]
    [InlineData("sdt-child-template")]
    [InlineData("sdt-source-archetype")]
    [InlineData("sdt-history-origin")]
    [InlineData("sdt-ordinal-term")]
    public void GivenTheTableWithoutARule_WhenClassified_ThenExactlyTheDifferencesItClassifiedAreUnclassifiedAndNamed(string id)
    {
        var table = CompositionOracleRuleTable.Load();
        var mutated = table.Without(id);
        var differences = AllDifferences;

        var unclassified = differences.Where(difference => mutated.Classify(difference).Length != 1).ToArray();

        unclassified.Length.ShouldBe(table.Rules.Single(rule => rule.Id == id).ExpectedHits.Values.Sum());
        unclassified.Select(difference => difference.Describe()).ShouldBe(differences.Where(difference => table.Classify(difference).Single().Id == id).Select(difference => difference.Describe()));
        Report(mutated, unclassified).ShouldContain(unclassified[0].Describe());
    }

    [Fact]
    public void GivenACaptureWithAPerturbedValue_WhenReadAndCompared_ThenThatDifferenceIsReportedUnclassifiedWithoutTheValue()
    {
        var oracleCase = CompositionOracleCases.Load(CompositionOracleCases.StackA).Single(c => c.Case == ObservationCase);
        var wire = JsonNode.Parse(OptFixtures.Text(oracleCase.File(CompositionOracleFormat.Flat)))!;
        wire["minimal/minimal:0/text"] = "perturbed canary";
        var table = CompositionOracleRuleTable.Load();

        var unclassified = CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Flat, wire).Differences.Where(difference => table.Classify(difference).Length != 1).ToArray();

        unclassified.Select(difference => difference.Describe()).ShouldBe([$"A {ObservationCase} Flat '/content[0]/data/events[0]/data/items[0]/value/value' (DV_TEXT) Differs"]);
        string report = Report(table, unclassified);
        report.ShouldContain("candidate rules: none");
        report.ShouldNotContain("canary");
        report.ShouldNotContain("first value");
    }

    [Fact]
    public void GivenACaptureThatNowCarriesTheHistoryOrigin_WhenReadAndCompared_ThenTheOriginRuleNoLongerClassifiesIt()
    {
        var oracleCase = CompositionOracleCases.Load(CompositionOracleCases.StackA).Single(c => c.Case == ObservationCase);
        var wire = JsonNode.Parse(OptFixtures.Text(oracleCase.File(CompositionOracleFormat.Flat)))!;
        var table = CompositionOracleRuleTable.Load();
        var before = CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Flat, wire.DeepClone());
        string derived = before.Ours["content"]![0]!["data"]!["origin"]!["value"]!.GetValue<string>();
        before.Differences.Where(difference => table.Classify(difference).Length != 1).ShouldBeEmpty("the unperturbed capture must be fully classified");

        // The same origin we derived, now explicit on the wire: the canonical difference stays, the evidence for the rule does not.
        wire["minimal/minimal:0/history_origin"] = derived;
        var unclassified = CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Flat, wire).Differences.Where(difference => table.Classify(difference).Length != 1).ToArray();

        unclassified.Select(difference => difference.Describe()).ShouldBe([$"A {ObservationCase} Flat '/content[0]/data/origin/value' (DV_DATE_TIME) Differs"]);
        table.Explain(unclassified[0]).ShouldBe("candidate rules: 'sdt-history-origin' (its predicate 'origin-from-earliest-event' is false)");
    }

    [Fact]
    public void GivenACaptureWithAnArchetypedEntryRemoved_WhenReadAndCompared_ThenTheMissingNodeIsReportedUnclassified()
    {
        var oracleCase = CompositionOracleCases.Load(CompositionOracleCases.StackA).Single(c => c.Case == ObservationCase);
        var wire = JsonNode.Parse(OptFixtures.Text(oracleCase.File(CompositionOracleFormat.Structured)))!;
        wire["minimal"]!.AsObject().Remove("minimal").ShouldBeTrue();
        var table = CompositionOracleRuleTable.Load();

        var unclassified = CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Structured, wire).Differences.Where(difference => table.Classify(difference).Length != 1).ToArray();

        unclassified.Select(difference => difference.Describe()).ShouldBe([$"A {ObservationCase} Structured '/content' (COMPOSITION) OracleOnly"]);
    }

    [Fact]
    public void GivenAModeWithoutATerminologyRow_WhenACaptureIsRead_ThenTheReadIsRefusedUnresolvedTermAndNoCodeIsInvented()
    {
        var oracleCase = CompositionOracleCases.Load(CompositionOracleCases.StackA).Single(c => c.Case == ObservationCase);
        var wire = JsonNode.Parse(OptFixtures.Text(oracleCase.File(CompositionOracleFormat.Flat)))!;

        var read = CompositionOracleComparer.Read(oracleCase, CompositionOracleFormat.Flat, wire, new SdtFormatOptions());

        read.IsSuccess.ShouldBeFalse();
        read.Issues.Select(issue => issue.Code + " " + issue.Path).ShouldBe(["unresolved-term /context/participations[0]"]);
        Should.Throw<ShouldAssertException>(() => CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Flat, wire, new SdtFormatOptions()))
            .Message.ShouldBe($"A {ObservationCase} Flat: the read was refused unresolved-term at '/context/participations[0]' (field {read.Issues[0].FieldOrdinal}).");
    }

    private static string[] ReadmeDivergenceIds()
    {
        var readme = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Oracle", "Sdt.README.md")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = readme.IndexOf("\n## Divergences\n", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0, "the README has no Divergences section");
        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        var section = end < 0 ? readme[start..] : readme[start..end];
        return [.. DivergenceBullet().Matches(section).Select(match => match.Groups["id"].Value)];
    }

    private static string Report(CompositionOracleRuleTable table, IReadOnlyList<CompositionDifference> unclassified)
    {
        var report = new StringBuilder($"{unclassified.Count} differences are not classified by exactly one rule:\n");
        foreach (var difference in unclassified.Take(MaxReported))
        {
            report.Append("- ").Append(difference.Describe()).Append("\n    ").Append(table.Explain(difference)).Append('\n');
        }

        return report.ToString();
    }

    private void WriteCounts(CompositionOracleRuleTable table)
    {
        var classified = AllDifferences.Select(difference => (Difference: difference, Rules: table.Classify(difference))).ToArray();
        output.WriteLine($"{Comparisons.Value.Length} reads compared, {classified.Length} differences");
        foreach (var rule in table.Rules)
        {
            var matches = classified.Where(entry => entry.Rules is [var only] && only == rule).ToArray();
            output.WriteLine($"{rule.Id}: {matches.Length}");
            foreach (var group in matches.GroupBy(entry => CompositionOracleRule.Scope(entry.Difference.Comparison.Case.Stack, entry.Difference.Comparison.Format)).OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                output.WriteLine($"    {group.Key}: {group.Count()} in {group.Select(entry => entry.Difference.Comparison.Case.Case).Distinct().Count()} cases");
            }
        }

        output.WriteLine($"unclassified: {classified.Count(entry => entry.Rules.Length != 1)}");
    }

    [GeneratedRegex(@"^- `(?<id>[a-z0-9]+(?:-[a-z0-9]+)*)`", RegexOptions.Multiline)]
    private static partial Regex DivergenceBullet();
}
