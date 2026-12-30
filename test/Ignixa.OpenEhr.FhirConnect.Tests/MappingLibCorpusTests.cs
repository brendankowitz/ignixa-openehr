// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.FhirConnectFeatures;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// ADR 2612 Appendix B 5: every mapping-lib <c>model/</c> file at the pinned commit either loads or is rejected for a
/// documented feature-matrix reason. The expected rejections are also the table in the feature matrix guide.
/// </summary>
public class MappingLibCorpusTests
{
    private const string LibraryRoot = "vendor/fhirconnect-mapping-lib";
    private const string FeatureMatrix = "docs/guides/fhir-connect-feature-matrix.md";
    private const string RejectionsHeading = "## Expected rejections in the vendored mapping-lib model/ corpus";
    private const int CorpusFileCount = 61;

    /// <summary>Each rejected file (relative to the vendored library) and the exact set of feature ids it is rejected for.</summary>
    private static readonly Dictionary<string, string[]> ExpectedRejections = new(StringComparer.Ordinal)
    {
        ["model/action/org.openehr/medication.v1.yml"] = [Link],
        ["model/admin_entry/org.highmed/person_data.v0.yml"] = [Link],
        ["model/cluster/org.openehr/dosage.v2.BackboneElement.yml"] = [MappingCode],
        ["model/cluster/org.openehr/dosage.v2.yml"] = [MappingCode],
        ["model/cluster/org.openehr/laboratory_test_analyte.v1.yml"] = [Link],
        ["model/cluster/org.openehr/specimen.v1.yml"] = [Link],
        ["model/cluster/org.openehr/timing_daily.v1.yml"] = [MappingCode],
        ["model/cluster/org.openehr/timing_non_daily.yml"] = [MappingCode],
        ["model/evaluation/org.openehr/vital_status.v1.yml"] = [Link],
        ["model/observation/org.openehr/laboratory_test_result.v1.yml"] = [Link],
        ["model/observation/org.openehr/medication_statement.v0.yml"] = [Link],
    };

    public static TheoryData<string> CorpusFiles()
    {
        var root = RepoRoot.Combine(LibraryRoot);
        var files = Directory.EnumerateFiles(RepoRoot.Combine(LibraryRoot + "/model"), "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal);
        return [.. files];
    }

    [Fact]
    public void GivenVendoredLibrary_WhenListingTheModelCorpus_ThenItHoldsThePinnedFileCount()
    {
        CorpusFiles().Count.ShouldBe(CorpusFileCount);
    }

    [Theory]
    [MemberData(nameof(CorpusFiles))]
    public void GivenMappingLibModelFile_WhenLoadedAlone_ThenItLoadsOrIsRejectedOnlyForItsDocumentedFeatures(string path)
    {
        var result = FhirConnectRepository.Load([new FhirConnectSource(path, File.ReadAllText(RepoRoot.Combine($"{LibraryRoot}/{path}")))]);

        var fatals = result.Issues.Where(issue => issue.Severity == FhirConnectIssueSeverity.Fatal).ToList();
        if (!ExpectedRejections.TryGetValue(path, out var features))
        {
            fatals.ShouldBeEmpty();
            result.Repository.Models.Count.ShouldBe(1);
            return;
        }

        fatals.Select(issue => issue.Code).Distinct().ShouldBe([FhirConnectIssueCodes.UnsupportedFeature]);
        fatals.Select(issue => issue.FeatureId!).Distinct().ShouldBe(features, ignoreOrder: true);
        result.Repository.Models.ShouldBeEmpty();
    }

    [Fact]
    public void GivenExpectedRejections_WhenCheckingTheVendoredLibrary_ThenEveryListedFileExists()
    {
        ExpectedRejections.Keys.Where(path => !File.Exists(RepoRoot.Combine($"{LibraryRoot}/{path}"))).ShouldBeEmpty();
    }

    [Fact]
    public void GivenFeatureMatrixGuide_WhenReadingItsExpectedRejectionsTable_ThenItMatchesTheTestedRejectionsExactly()
    {
        var documented = ReadRejectionsTable(File.ReadAllLines(RepoRoot.Combine(FeatureMatrix)));

        documented.Keys.ShouldBe(ExpectedRejections.Keys, ignoreOrder: true);
        foreach (var (path, features) in ExpectedRejections)
        {
            documented[path].ShouldBe(features, ignoreOrder: true, path);
        }
    }

    /// <summary>
    /// Reads the rows of the table under <see cref="RejectionsHeading"/>: <c>| `path` | `id`, `id` |</c>. The header row
    /// and the separator row are skipped; the table ends at the first line that is not a row.
    /// </summary>
    private static Dictionary<string, string[]> ReadRejectionsTable(string[] lines)
    {
        var start = Array.IndexOf(lines, RejectionsHeading);
        start.ShouldBeGreaterThanOrEqualTo(0, $"the guide has no '{RejectionsHeading}' section");
        var rows = lines.Skip(start + 1)
            .SkipWhile(line => !line.StartsWith('|', StringComparison.Ordinal))
            .TakeWhile(line => line.StartsWith('|', StringComparison.Ordinal))
            .Skip(2)
            .Select(line => line.Trim('|').Split('|', StringSplitOptions.TrimEntries));

        var table = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var cells in rows)
        {
            cells.Length.ShouldBe(2, string.Join("|", cells));
            table.Add(cells[0].Trim('`'), [.. cells[1].Split(',', StringSplitOptions.TrimEntries).Select(id => id.Trim('`'))]);
        }

        return table;
    }
}
