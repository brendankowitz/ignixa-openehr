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
/// Compares the web template of every CNF OPT that EHRbase 2.39.0 accepted with EHRbase's own web template
/// (<c>vendor/ehrbase-oracle</c>, evidence, not specification). Every difference must be classified by exactly one rule
/// of <c>Oracle/oracle-differences.json</c>, and every rule names a divergence documented in the Sdt README.
/// </summary>
public partial class WebTemplateOracleTests(ITestOutputHelper output)
{
    private const string MinimalObservationOpt = "cnf/valid_templates/minimal/minimal_observation.opt";
    private const string MinimalObservationCapture = "ehrbase-oracle/templates/web-templates/minimal/minimal_observation.opt.webtemplate.json";
    private const int MaxReported = 200;
    private const string ObsEvaOpt = "cnf/valid_templates/minimal_entry_combination/obs_eva.opt";
    private const string ObsEvaCapture = "ehrbase-oracle/templates/web-templates/minimal_entry_combination/obs_eva.opt.webtemplate.json";

    // An OPT that declares the xsi namespace without its colon, so EHRbase reads none of its typed constraints.
    private const string CaseOpt = "cnf/valid_templates/cache/case.opt";
    private const string CaseCapture = "ehrbase-oracle/templates/web-templates/cache/case.opt.webtemplate.json";

    private static readonly Lazy<(OracleCase Case, IReadOnlyList<OracleDifference> Differences)[]> Comparisons =
        new(() => [.. OracleCases.Load().Select(oracleCase => (oracleCase, OracleComparer.Compare(oracleCase)))]);

    [Fact]
    public void GivenTheUploadLog_WhenListed_ThenItsCapturesAreExactlyThe30LinkedCaptureFilesAndEveryOptExists()
    {
        var uploads = OracleCases.Uploads();

        uploads.Count.ShouldBe(30);
        uploads.Select(upload => upload.CaptureFile).Order(StringComparer.Ordinal).ShouldBe(OracleCases.CaptureFiles());
        uploads.ShouldAllBe(upload => File.Exists(Path.Combine(AppContext.BaseDirectory, upload.OptFile)));
    }

    [Fact]
    public void GivenEveryUpload_WhenItsOptIsLinkedToItsCapture_ThenTheOptIsTheUploadedBytesAndTheTemplateIdIsTheRecordedOne()
    {
        var failures = OracleCases.Uploads()
            .Select(upload => OracleCases.ProvenanceFailure(OracleCases.Load(upload.OptFile, upload.CaptureFile), upload.Sha256, upload.TemplateId))
            .OfType<string>()
            .ToArray();

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnUploadRecordForADifferentOpt_WhenCheckedForProvenance_ThenTheFailureNamesTheCaseAndBothMismatches()
    {
        var upload = OracleCases.Uploads().Single(candidate => candidate.OptFile == MinimalObservationOpt);
        var other = OracleCases.Uploads().First(candidate => candidate.OptFile != MinimalObservationOpt);
        var oracleCase = OracleCases.Load(upload.OptFile, upload.CaptureFile);

        OracleCases.ProvenanceFailure(oracleCase, upload.Sha256, upload.TemplateId).ShouldBeNull();
        OracleCases.ProvenanceFailure(oracleCase, other.Sha256, other.TemplateId).ShouldBe(
            $"{oracleCase.Name}: '{MinimalObservationOpt}' has SHA-256 {upload.Sha256}, the upload log recorded {other.Sha256}; "
            + $"generated templateId '{oracleCase.TemplateId}', the upload log recorded template_id '{other.TemplateId}'");
    }

    [Fact]
    public void GivenEveryCapture_WhenComparedWithTheGeneratedWebTemplate_ThenEveryDifferenceIsClassifiedByExactlyOneRule()
    {
        var table = OracleRuleTable.Load();

        WriteCounts(table);
        var unclassified = Comparisons.Value.SelectMany(comparison => comparison.Differences).Where(difference => table.Classify(difference).Length != 1).ToArray();

        Comparisons.Value.Length.ShouldBe(30);
        unclassified.Length.ShouldBe(0, Report(table, unclassified));
    }

    [Fact]
    public void GivenTheRuleTable_WhenEveryCaptureIsCompared_ThenEveryRuleClassifiesAtLeastOneDifference()
    {
        var table = OracleRuleTable.Load();
        var differences = Comparisons.Value.SelectMany(comparison => comparison.Differences).ToArray();

        table.Rules.Where(rule => !differences.Any(rule.Matches)).Select(rule => rule.Id).ShouldBeEmpty("rules that classify nothing must be removed");
    }

    [Fact]
    public void GivenTheRuleTable_WhenRead_ThenEveryDivergenceIdIsABulletOfTheReadmeDivergencesSection()
    {
        var documented = ReadmeDivergenceIds();

        documented.ShouldBeUnique();
        OracleRuleTable.Load().Rules.Select(rule => rule.Divergence).Distinct().Where(id => !documented.Contains(id)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheTableWithoutTheIdSuffixRule_WhenClassified_ThenExactlyTheDifferencesItClassifiedAreUnclassified()
    {
        var table = OracleRuleTable.Load();
        var mutated = table.Without("id-suffix");
        var differences = Comparisons.Value.SelectMany(comparison => comparison.Differences).ToArray();

        var unclassified = differences.Where(difference => mutated.Classify(difference).Length != 1).ToArray();

        unclassified.Length.ShouldBeGreaterThan(0);
        unclassified.Select(difference => difference.Describe()).ShouldBe(differences.Where(difference => table.Classify(difference).Single().Id == "id-suffix").Select(difference => difference.Describe()));
        unclassified.ShouldAllBe(difference => difference.Member.ToString() == "id");
        mutated.Explain(unclassified[0]).ShouldBe("no rule matched: 'root-name' covers the member but its condition 'root-named-after-template-id' is false");
    }

    [Fact]
    public void GivenACaptureWithAnUndocumentedValue_WhenComparedAndClassified_ThenThatDifferenceIsReportedUnclassified()
    {
        var oracleCase = OracleCases.Load(MinimalObservationOpt, MinimalObservationCapture);
        var perturbed = oracleCase with { Oracle = Perturb(oracleCase.Oracle, "/context/start_time", "max", 7) };
        var table = OracleRuleTable.Load();

        var unclassified = OracleComparer.Compare(perturbed).Where(difference => table.Classify(difference).Length != 1).ToArray();

        unclassified.Select(difference => difference.Describe()).ShouldBe(
            ["minimal/minimal_observation.opt.webtemplate.json '/context/start_time' (DV_DATE_TIME) max: Differs; ours 1, EHRbase 7"]);
        table.Explain(unclassified[0]).ShouldBe("no rule covers member 'max' with change Differs");
    }

    [Fact]
    public void GivenAnIdSuffixThatIsNotOneAbove_WhenClassified_ThenTheIdSuffixRuleCoversButDoesNotClassifyIt()
    {
        var oracleCase = OracleCases.Load("cnf/valid_templates/minimal_entry_combination/obs_eva.opt", "ehrbase-oracle/templates/web-templates/minimal_entry_combination/obs_eva.opt.webtemplate.json");
        var perturbed = oracleCase with { Oracle = Perturb(oracleCase.Oracle, "/content[openEHR-EHR-EVALUATION.minimal.v1]", "id", "minimal3") };
        var table = OracleRuleTable.Load();

        var unclassified = OracleComparer.Compare(perturbed).Where(difference => table.Classify(difference).Length != 1).ToArray();

        unclassified.Select(difference => difference.Describe()).ShouldBe(
            ["minimal_entry_combination/obs_eva.opt.webtemplate.json '/content[openEHR-EHR-EVALUATION.minimal.v1]' (EVALUATION) id: Differs; ours \"minimal_1\", EHRbase \"minimal3\""]);
        table.Explain(unclassified[0]).ShouldBe(
            "no rule matched: 'id-suffix' covers the member but its condition 'ours-suffix-one-below' is false; "
            + "'root-name' covers the member but its condition 'root-named-after-template-id' is false");
    }

    [Fact]
    public void GivenACaptureWithAnArchetypedNodeDeleted_WhenComparedAndClassified_ThenTheMissingNodeIsReportedUnclassified()
    {
        const string evaluation = "/content[openEHR-EHR-EVALUATION.minimal.v1]";
        var oracleCase = OracleCases.Load(ObsEvaOpt, ObsEvaCapture);
        var table = OracleRuleTable.Load();
        OracleComparer.Compare(oracleCase).Where(difference => table.Classify(difference).Length != 1).ShouldBeEmpty("the unperturbed capture must be fully classified");
        var perturbed = oracleCase with { Oracle = Delete(oracleCase.Oracle, evaluation) };

        var unclassified = OracleComparer.Compare(perturbed).Where(difference => table.Classify(difference).Length != 1).ToArray();

        unclassified.ShouldAllBe(difference => difference.Member.ToString() == "#node" && difference.Change == OracleChange.OursOnly);
        unclassified.Select(difference => difference.Describe()).ShouldContain(description => description.Contains($"'{evaluation}'", StringComparison.Ordinal));
        table.Explain(unclassified[0]).ShouldStartWith("no rule matched");
    }

    [Fact]
    public void GivenACaptureWithTwoArchetypedSiblingsSwapped_WhenComparedAndClassified_ThenTheChildOrderIsReportedUnclassified()
    {
        var oracleCase = OracleCases.Load(ObsEvaOpt, ObsEvaCapture);
        var table = OracleRuleTable.Load();
        OracleComparer.Compare(oracleCase).Where(difference => table.Classify(difference).Length != 1).ShouldBeEmpty("the unperturbed capture must be fully classified");
        var perturbed = oracleCase with
        {
            Oracle = Swap(oracleCase.Oracle, "/content[openEHR-EHR-OBSERVATION.minimal.v1]", "/content[openEHR-EHR-EVALUATION.minimal.v1]"),
        };

        var unclassified = OracleComparer.Compare(perturbed).Where(difference => table.Classify(difference).Length != 1).ToArray();

        unclassified.Select(difference => difference.Describe()).ShouldBe(
            ["minimal_entry_combination/obs_eva.opt.webtemplate.json '' (COMPOSITION) #children-order: Differs; "
             + "ours [\"category\",\"minimal\",\"minimal_1\",\"language\",\"territory\",\"composer\",\"context\"], "
             + "EHRbase [\"category\",\"minimal_1\",\"minimal\",\"composer\",\"language\",\"context\",\"territory\"]"]);
        table.Explain(unclassified[0]).ShouldStartWith("no rule matched");
    }

    [Theory]
    [InlineData("", 7, "'' (COMPOSITION) min: Differs; ours 1, EHRbase 7")]
    [InlineData("/context", 2, "'/context' (EVENT_CONTEXT) min: Differs; ours 1, EHRbase 2")]
    public void GivenTheMalformedNamespaceCaptureWithAMinChanged_WhenComparedAndClassified_ThenThatMinIsReportedUnclassified(string aqlPath, int min, string expected)
    {
        var oracleCase = OracleCases.Load(CaseOpt, CaseCapture);
        var table = OracleRuleTable.Load();
        OracleComparer.Compare(oracleCase).Where(difference => table.Classify(difference).Length != 1).ShouldBeEmpty("the unperturbed capture must be fully classified");
        var perturbed = oracleCase with { Oracle = Perturb(oracleCase.Oracle, aqlPath, "min", min) };

        var unclassified = OracleComparer.Compare(perturbed).Where(difference => table.Classify(difference).Length != 1).ToArray();

        // The root's min is never a malformed-namespace difference; below it, EHRbase's min must be the RM default (0 for context).
        unclassified.Select(difference => difference.Describe()).ShouldBe(["cache/case.opt.webtemplate.json " + expected]);
        table.Explain(unclassified[0]).ShouldStartWith("no rule matched");
    }

    [Theory]
    [InlineData("/content[openEHR-EHR-SECTION.s.v0,'Section #0']/items[at0001]/value", "/content[openEHR-EHR-SECTION.s.v0 and name/value='Section #0']/items[at0001]/value")]
    [InlineData("/items[at0004,'It\\'s']", "/items[at0004 and name/value='It\\'s']")]
    public void GivenBothNamePredicateForms_WhenParsed_ThenTheCanonicalPathsAreEqual(string ours, string ehrbase)
    {
        OraclePath.Parse(ehrbase).Canonical.ShouldBe(ours);
        OraclePath.Parse(ours).Canonical.ShouldBe(ours);
    }

    [Fact]
    public void GivenAPathWithAndWithoutANamePredicate_WhenCompared_ThenOnlyTheNamedOneNarrowsTheOther()
    {
        var unnamed = OraclePath.Parse("/content[openEHR-EHR-SECTION.s.v0]/items[at0001]");
        var named = OraclePath.Parse("/content[openEHR-EHR-SECTION.s.v0 and name/value='A']/items[at0001]");

        unnamed.IsNarrowedBy(named).ShouldBeTrue();
        named.IsNarrowedBy(unnamed).ShouldBeFalse();
        unnamed.WithoutNames.ShouldBe(named.WithoutNames);
    }

    private static JsonObject Perturb(JsonObject document, string aqlPath, string member, JsonNode value)
    {
        var copy = document.DeepClone().AsObject();
        var node = OracleTreeNode.Flatten(copy["tree"]!.AsObject()).Single(candidate => candidate.AqlPath == aqlPath);
        node.Json[member] = value;
        return copy;
    }

    private static JsonObject Delete(JsonObject document, string aqlPath)
    {
        var copy = document.DeepClone().AsObject();
        var node = OracleTreeNode.Flatten(copy["tree"]!.AsObject()).Single(candidate => candidate.AqlPath == aqlPath);
        var siblings = node.Parent!.Json["children"]!.AsArray();
        siblings.Remove(node.Json);
        return copy;
    }

    private static JsonObject Swap(JsonObject document, string firstAqlPath, string secondAqlPath)
    {
        var copy = document.DeepClone().AsObject();
        var nodes = OracleTreeNode.Flatten(copy["tree"]!.AsObject());
        var first = nodes.Single(candidate => candidate.AqlPath == firstAqlPath);
        var second = nodes.Single(candidate => candidate.AqlPath == secondAqlPath);
        first.Parent.ShouldBeSameAs(second.Parent, "only siblings are swapped");
        var siblings = first.Parent!.Json["children"]!.AsArray();
        var firstIndex = siblings.IndexOf(first.Json);
        var secondIndex = siblings.IndexOf(second.Json);
        siblings.Remove(first.Json);
        siblings.Remove(second.Json);
        siblings.Insert(Math.Min(firstIndex, secondIndex), second.Json);
        siblings.Insert(Math.Max(firstIndex, secondIndex), first.Json);
        return copy;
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

    private static string Report(OracleRuleTable table, IReadOnlyList<OracleDifference> unclassified)
    {
        var report = new StringBuilder($"{unclassified.Count} differences are not classified by exactly one rule:\n");
        foreach (var difference in unclassified.Take(MaxReported))
        {
            report.Append("- ").Append(difference.Describe()).Append("\n    ").Append(table.Explain(difference)).Append('\n');
        }

        return report.ToString();
    }

    private void WriteCounts(OracleRuleTable table)
    {
        var classified = Comparisons.Value
            .SelectMany(comparison => comparison.Differences)
            .Select(difference => (Difference: difference, Rules: table.Classify(difference)))
            .ToArray();
        output.WriteLine($"{Comparisons.Value.Length} captures compared, {classified.Length} differences");
        foreach (var rule in table.Rules)
        {
            var matches = classified.Where(entry => entry.Rules is [var only] && only == rule).ToArray();
            output.WriteLine($"{rule.Id} ({rule.Divergence}): {matches.Length}");
            foreach (var group in matches.GroupBy(entry => entry.Difference.Case.Name).OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                output.WriteLine($"    {group.Key}: {group.Count()}");
            }
        }

        output.WriteLine($"unclassified: {classified.Count(entry => entry.Rules.Length != 1)}");
    }

    [GeneratedRegex(@"^- `(?<id>[a-z0-9]+(?:-[a-z0-9]+)*)`", RegexOptions.Multiline)]
    private static partial Regex DivergenceBullet();
}
