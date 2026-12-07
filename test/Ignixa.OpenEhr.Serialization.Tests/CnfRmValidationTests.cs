// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Every positive openEHR CNF fixture (classified as in <see cref="CnfCanonicalJsonRoundTripTests"/>) passes the lexical
/// and invariant rules of <see cref="RmValidator.Validate"/>: compositions and EHR_STATUS documents with no issue at all,
/// contribution payloads with nothing beyond what <see cref="RmValidator.CheckMandatory"/> already reports (their
/// server-assigned <c>uid</c>, <c>contribution</c> and <c>time_committed</c> are absent), except the listed fixtures.
/// </summary>
public class CnfRmValidationTests
{
    private const string PlaceholderUid = "__THIS_SHOULD_BE_MODIFIED_BY_THE_TEST_::piri.ehrscape.com::1";

    /// <summary>
    /// These fixtures hold placeholder text that the upstream Robot suite is expected to replace before posting.
    /// As written, the values are not OBJECT_VERSION_IDs, so validation rejects them.
    /// </summary>
    private static readonly Dictionary<string, (string Location, string Value)> PlaceholderPrecedingVersionUids = new()
    {
        ["contributions/valid/minimal/minimal_admin.contribution.amendment.complete.json"] = ("$.versions[0]", PlaceholderUid),
        ["contributions/valid/minimal/minimal_admin.contribution.amendment.incomplete.json"] = ("$.versions[0]", PlaceholderUid),
        ["contributions/valid/minimal/minimal_admin.contribution.creation_amendment.json"] = ("$.versions[1]", PlaceholderUid),
        ["contributions/valid/minimal/minimal_admin.contribution.creation_deleted.json"] = ("$.versions[1]", PlaceholderUid),
        ["contributions/valid/minimal/minimal_admin.contribution.deleted.deleted.json"] = ("$.versions[0]", "__THIS_SHOULD_BE_MODIFIED_BY_THE_TEST_"),
        ["contributions/valid/minimal/minimal_admin.contribution.modification.complete.json"] = ("$.versions[0]", PlaceholderUid),
        ["contributions/valid/minimal/minimal_admin.contribution.modification.incomplete.json"] = ("$.versions[0]", PlaceholderUid),
        ["contributions/valid/minimal_persistent/minimal_persistent.contribution.modification.json"] = ("$.versions[0]", "{{composition_version_uid}}"),
    };

    /// <summary>
    /// These vendored fixtures contain an empty <c>preceding_version_uid.value</c>. An empty string is not an
    /// OBJECT_VERSION_ID, so the validation gate rejects it.
    /// </summary>
    private static readonly Dictionary<string, (string Location, string Value)> LiteralEmptyPrecedingVersionUids = new()
    {
        ["contributions/valid/minimal/folder.contribution.modification.json"] = ("$.versions[0]", string.Empty),
        ["contributions/valid/minimal/status.contribution.modification.json"] = ("$.versions[0]", string.Empty),
    };

    private static readonly Dictionary<string, (string Location, string Value)> ExpectedPrecedingVersionUidRejections =
        PlaceholderPrecedingVersionUids.Concat(LiteralEmptyPrecedingVersionUids).ToDictionary();

    public static TheoryData<string> Compositions => CnfFixtures.Compositions;

    public static TheoryData<string> EhrStatuses => CnfFixtures.EhrStatuses;

    public static TheoryData<string> Contributions => CnfFixtures.Contributions;

    [Theory]
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenValidated_ThenThereAreNoIssues(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        var model = OpenEhrJson.Deserialize(input.RootElement.GetRawText(), "COMPOSITION");

        Describe(RmValidator.Validate(model)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(EhrStatuses))]
    public void GivenEhrStatusFixture_WhenValidated_ThenThereAreNoIssues(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));

        var model = OpenEhrJson.Deserialize(input.RootElement.GetRawText(), "EHR_STATUS");

        Describe(RmValidator.Validate(model)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Contributions))]
    public void GivenContributionPayloadFixture_WhenItsVersionsAndAuditAreValidated_ThenOnlyListedPrecedingVersionUidsAreNewIssues(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));
        string[] expected = ExpectedPrecedingVersionUidRejections.TryGetValue(path, out var precedingVersionUid)
            ? [$"{precedingVersionUid.Location}/preceding_version_uid/value|{RmValidationRules.ObjectVersionIdValue}"]
            : [];

        var newIssues = new List<string>();
        if (input.RootElement.TryGetProperty("audit", out var audit))
        {
            newIssues.AddRange(IssuesBeyondMandatory(audit, "AUDIT_DETAILS", "$.audit"));
        }

        var index = 0;
        foreach (var version in input.RootElement.GetProperty("versions").EnumerateArray())
        {
            newIssues.AddRange(IssuesBeyondMandatory(version, "ORIGINAL_VERSION", $"$.versions[{index++}]"));
        }

        newIssues.ShouldBe(expected);
    }

    [Fact]
    public void GivenTheListedPrecedingVersionUids_WhenComparedWithTheFixtures_ThenEachIsAPositiveContributionHoldingThatValue()
    {
        var contributions = ((IEnumerable<object[]>)CnfFixtures.Contributions).Select(row => (string)row[0]).ToHashSet(StringComparer.Ordinal);

        foreach (var (path, (location, value)) in ExpectedPrecedingVersionUidRejections)
        {
            contributions.ShouldContain(path);
            using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));
            var version = input.RootElement.GetProperty("versions")[int.Parse(location[^2..^1], System.Globalization.CultureInfo.InvariantCulture)];
            version.GetProperty("preceding_version_uid").GetProperty("value").GetString().ShouldBe(value, path);
        }
    }

    private static IEnumerable<string> IssuesBeyondMandatory(JsonElement json, string rmTypeName, string location)
    {
        var model = OpenEhrJson.Deserialize(json.GetRawText(), rmTypeName);
        var mandatory = RmValidator.CheckMandatory(model);
        var all = RmValidator.Validate(model);

        mandatory.ShouldBeSubsetOf(all);
        return Describe(all.Except(mandatory)).Select(issue => location + issue);
    }

    private static IEnumerable<string> Describe(IEnumerable<RmValidationIssue> issues) =>
        issues.Select(issue => $"{issue.Path}|{issue.Rule}");
}
