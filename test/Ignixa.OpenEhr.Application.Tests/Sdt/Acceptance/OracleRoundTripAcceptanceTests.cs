// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.Sdt;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// Acceptance (guards): every FLAT and STRUCTURED readback EHRbase 2.39.0 produced for a composition it accepted, committed
/// through the mediator with the operator's participation mode row and read back, is EHRbase's canonical readback of the
/// case up to exactly the documented divergences (<see cref="OracleDivergence"/>, each count pinned); canonical XML and
/// the FLAT and STRUCTURED answers, committed again, read back to the same composition; and every answer's warnings are
/// counted once, in the shared order. Fixtures EHRbase refused on create are out of scope, with their count pinned; the
/// nine accepted cases whose create this server refuses, for a template finding EHRbase did not make, are pinned with that
/// finding.
/// </summary>
public sealed class OracleRoundTripAcceptanceTests(OracleRoundTripRun run, ITestOutputHelper output) : IClassFixture<OracleRoundTripRun>
{
    private const int MaxReported = 50;

    private const string TemporalFinding =
        "Unprocessable: /content/activities/description/items/value/value: The value is not valid ISO 8601 text or does not satisfy the OPT date and time constraint. (temporal)";

    private const string ProportionIntegralityFinding =
        "Unprocessable: /content/description/items/value: The value does not satisfy the OPT primitive constraint. (primitive)";

    [Theory]
    [InlineData(OracleCompositionCases.StackA, 72, 46, 26)]
    [InlineData(OracleCompositionCases.StackC, 15, 12, 3)]
    public void GivenAStackSummary_WhenListed_ThenItsAcceptedCasesAreRoundTrippedAndTheCasesRefusedOnCreateAreSkipped(string stack, int rows, int accepted, int refused)
    {
        OracleCompositionCases.Rows(stack).Count.ShouldBe(rows);
        OracleCompositionCases.Accepted(stack).Count.ShouldBe(accepted);
        OracleCompositionCases.Rows(stack).Count(row => row["create"]!.GetValue<int>() != 204).ShouldBe(refused);
    }

    [Fact]
    public void GivenTheUploadLogs_WhenListed_ThenStackAHasTwentySixPrimaryUploadsAndStackCNamesThreeVariantOpts()
    {
        OracleCompositionCases.PrimaryTemplates().Count.ShouldBe(26);
        OracleCompositionCases.VariantTemplates().ShouldBe(
        [
            "valid_templates/minimal/cache_updated.opt",
            "valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt",
            "valid_templates/minimal/minimal_admin_updated.opt",
        ]);
    }

    [Fact]
    public void GivenEveryAcceptedFixture_WhenCommittedAndReadInAllFourOutputs_ThenEveryStepSucceedsButThePinnedRefusedCreates()
    {
        output.WriteLine($"{run.RoundTrips.Count} fixtures round-tripped in {run.Elapsed.TotalSeconds:F1} s, {run.CreateRefusals.Count} creates refused, {run.Failures.Count} other failed steps");

        run.Failures.ShouldBeEmpty();
        run.RoundTrips.Count.ShouldBe(98);
        run.RoundTrips.Count(r => r.Case.Stack == OracleCompositionCases.StackC).ShouldBe(10);
    }

    [Fact]
    public void GivenTheAcceptedFixturesTheServerRefuses_WhenCreated_ThenEachIsAPinnedTemplateFindingInBothFormats()
    {
        var refused = run.CreateRefusals.Select(r => (Case: r.Case.ToString(), r.Shape, r.Problem)).ToArray();

        refused.Length.ShouldBe(18);
        refused.Select(r => r.Shape).ShouldBe(Enumerable.Range(0, 9).SelectMany(_ => (SdtShape[])[SdtShape.Flat, SdtShape.Structured]));
        refused.Select(r => (r.Case, r.Problem)).Distinct().ShouldBe(
        [
            // EHRbase read back the source's PT60M as PT1H, which the OPT's duration pattern PTM (minutes only) does not
            // admit; the CNF source itself commits (TemplateCommitGateTests).
            ("A minimal_instruction_4.composition.json-d8782bee", TemporalFinding),

            // The CNF source's own PT30M is outside the OPT's duration pattern PDTH (days and hours), which EHRbase did
            // not check.
            ("A obs_inst.composition.xml-cf562c3d", TemporalFinding),

            // These seven fixtures contain fractions, whose computed DV_PROPORTION.is_integral is true
            // under the RM. The variant OPT requires false, so both input formats fail the Boolean constraint.
            .. OracleCompositionCases.Accepted(OracleCompositionCases.StackC)
                .Where(c => c.Template == "valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt")
                .Select(c => (c.ToString(), ProportionIntegralityFinding)),
        ]);
    }

    [Fact]
    public void GivenEveryRoundTrip_WhenOurCanonicalReadbackIsComparedWithEhrbases_ThenEveryDifferenceIsClassifiedByExactlyOneRule()
    {
        var classified = Classified();
        foreach (OracleDivergence rule in OracleDivergence.All)
        {
            var hits = classified.Where(entry => entry.Rules is [var only] && only == rule)
                .GroupBy(entry => entry.RoundTrip.Scope, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => $"{group.Key}={group.Count()}");
            output.WriteLine($"{rule.Id}: {string.Join(", ", hits)}");
        }

        var unclassified = classified.Where(entry => entry.Rules.Length != 1).ToArray();

        classified.Length.ShouldBeGreaterThan(0);
        unclassified.Length.ShouldBe(0, Report(unclassified));
    }

    [Fact]
    public void GivenEveryRoundTrip_WhenClassified_ThenEachRuleClassifiesExactlyItsPinnedCountPerStackAndFormat()
    {
        var classified = Classified();

        foreach (OracleDivergence rule in OracleDivergence.All)
        {
            Dictionary<string, int> actual = classified
                .Where(entry => entry.Rules is [var only] && only == rule)
                .GroupBy(entry => entry.RoundTrip.Scope, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
            actual.OrderBy(pair => pair.Key, StringComparer.Ordinal).ShouldBe(rule.ExpectedHits.OrderBy(pair => pair.Key, StringComparer.Ordinal), rule.Id);
        }
    }

    [Fact]
    public void GivenEveryRoundTrip_WhenReadAsCanonicalXml_ThenItIsTheCanonicalJsonComposition()
    {
        run.RoundTrips.Where(r => !JsonNode.DeepEquals(r.OursFromXml, r.Ours)).Select(r => r.ToString()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenEveryRoundTrip_WhenItsFlatAnswerIsCommittedAgain_ThenItReadsBackToTheSameCanonicalComposition()
    {
        run.RoundTrips.Where(r => !SameButRootUid(r.FlatReread, r.Ours)).Select(r => r.ToString()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenEveryRoundTrip_WhenItsStructuredAnswerIsCommittedAgain_ThenItReadsBackToTheSameCanonicalComposition()
    {
        run.RoundTrips.Where(r => !SameButRootUid(r.StructuredReread, r.Ours)).Select(r => r.ToString()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenEveryCase_WhenCommittedFromFlatAndFromStructured_ThenBothAreTheSameCompositionWithTheSameWarnings()
    {
        var pairs = run.RoundTrips.GroupBy(r => r.Case).Select(group => group.ToArray()).ToArray();

        pairs.Length.ShouldBe(49);
        foreach (OracleRoundTrip[] pair in pairs)
        {
            pair.Select(r => r.Shape).ShouldBe([SdtShape.Flat, SdtShape.Structured]);
            SameButRootUid(pair[0].Ours, pair[1].Ours).ShouldBeTrue(pair[0].Case.ToString());
            pair[1].CreateWarnings.ShouldBe(pair[0].CreateWarnings, pair[0].Case.ToString());
        }
    }

    [Fact]
    public void GivenEveryRoundTrip_WhenItsAnswersAreRead_ThenCanonicalCarriesNoWarningsAndFlatAndStructuredCarryTheWebTemplatesOnce()
    {
        foreach (OracleRoundTrip roundTrip in run.RoundTrips)
        {
            string label = roundTrip.ToString();
            roundTrip.ReadWarnings["json"].ShouldBeEmpty(label);
            roundTrip.ReadWarnings["xml"].ShouldBeEmpty(label);
            roundTrip.ReadWarnings["flat"].ShouldBe(roundTrip.WebTemplateWarnings, label);
            roundTrip.ReadWarnings["structured"].ShouldBe(roundTrip.WebTemplateWarnings, label);
        }
    }

    [Fact]
    public void GivenEveryRoundTrip_WhenCreated_ThenItsWarningsIncludeTheWebTemplatesAndAreCountedOnceInTheSharedOrder()
    {
        foreach (OracleRoundTrip roundTrip in run.RoundTrips)
        {
            string label = roundTrip.ToString();
            ImmutableArray<SdtWarningCount> warnings = roundTrip.CreateWarnings;
            warnings.Select(w => w.Code).ShouldBeUnique(label);
            warnings.Select(w => Order(w.Code)).ShouldBeInOrder(SortDirection.Ascending, label);
            warnings.ShouldAllBe(w => w.Count > 0, label);
            foreach (SdtWarningCount generated in roundTrip.WebTemplateWarnings)
            {
                warnings.Single(w => w.Code == generated.Code).Count.ShouldBeGreaterThanOrEqualTo(generated.Count, label);
            }
        }
    }

    private static int Order(string code) => code == SdtWarningCount.Other ? SdtWarningCount.Codes.Length : SdtWarningCount.Codes.IndexOf(code);

    private static bool SameButRootUid(JsonObject left, JsonObject right) =>
        JsonNode.DeepEquals(CanonicalComparer.WithoutRootUid(left), CanonicalComparer.WithoutRootUid(right));

    private (OracleRoundTrip RoundTrip, CanonicalDifference Difference, OracleDivergence[] Rules)[] Classified() =>
    [
        .. run.RoundTrips.SelectMany(r => r.Differences.Select(d => (r, d, OracleDivergence.Classify(r, d)))),
    ];

    private static string Report(IReadOnlyCollection<(OracleRoundTrip RoundTrip, CanonicalDifference Difference, OracleDivergence[] Rules)> unclassified)
    {
        var report = new StringBuilder($"{unclassified.Count} differences are not classified by exactly one rule:\n");
        foreach (var (roundTrip, difference, rules) in unclassified.Take(MaxReported))
        {
            string candidates = string.Join(", ", OracleDivergence.All.Where(rule => rule.Covers(difference)).Select(rule => rule.Id));
            report.Append("- ").Append(roundTrip).Append(' ').Append(difference)
                .Append(rules.Length > 1 ? $" classified by {rules.Length} rules" : $"; candidate rules: {(candidates.Length == 0 ? "none" : candidates)}")
                .Append('\n');
        }

        return report.ToString();
    }
}
