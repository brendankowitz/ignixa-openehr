// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The canonical XML the writer produces for every openEHR CNF canonical JSON fixture (compositions, EHR_STATUSes and the
/// audits and versions of contribution payloads) is valid against the vendored ITS-XML schemas, with no error and no warning,
/// and the V1 profile differs from V2 only by the namespace URI.
/// </summary>
/// <remarks>
/// The one exception is data, not the writer: the contribution payloads are REST commit requests, which omit what the server
/// assigns on commit (<c>AUDIT_DETAILS.time_committed</c>, <c>VERSION.contribution</c>, the commit audit's
/// <c>time_committed</c> and, for new versions, <c>ORIGINAL_VERSION.uid</c>), all mandatory in the RM and the XSD. Those fixtures
/// are listed in
/// <see cref="ServerAssignedAttributesMissing"/> with the exact errors they produce; the validator then skips the rest of the
/// offending element, so further tests fill the server-assigned attributes in: the empty <c>preceding_version_uid</c>
/// placeholders listed in <see cref="EmptyPrecedingVersionUidPlaceholder"/> are then the only diagnostic, located at that
/// element, and with them replaced by a real uid every payload has no schema diagnostic at all.
/// </remarks>
public partial class CnfCanonicalXmlWriterTests
{
    private const string AuditWithoutTimeCommitted =
        "Error: The element 'audit_details' in namespace 'http://schemas.openehr.org/v2' has invalid child element 'change_type' in namespace 'http://schemas.openehr.org/v2'. "
        + "List of possible elements expected: 'time_committed' in namespace 'http://schemas.openehr.org/v2'.";

    private const string VersionWithoutContribution =
        "Error: The element 'version' in namespace 'http://schemas.openehr.org/v2' has invalid child element 'commit_audit' in namespace 'http://schemas.openehr.org/v2'. "
        + "List of possible elements expected: 'contribution' in namespace 'http://schemas.openehr.org/v2'.";

    private const string EmptyNonEmptyToken =
        "Error: The 'http://schemas.openehr.org/v2:value' element is invalid - The value '' is invalid according to its datatype "
        + "'http://schemas.openehr.org/v2:NonEmptyToken' - The actual length is less than the MinLength value.";

    private const string EmptyPrecedingVersionUidXml = "<preceding_version_uid><value></value></preceding_version_uid>";

    /// <summary>Contribution payloads whose audit (root 0) or versions (roots 1..n) lack server-assigned mandatory attributes.</summary>
    private static readonly Dictionary<string, string[]> ServerAssignedAttributesMissing = new(StringComparer.Ordinal)
    {
        ["contributions/valid/minimal/folder.contribution.creation.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/folder.contribution.modification.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.amendment.complete.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.amendment.incomplete.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.creation_amendment.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.creation_deleted.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.deleted.deleted.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.modification.complete.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_admin.contribution.modification.incomplete.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_evaluation.contribution.json"] = [AuditWithoutTimeCommitted],
        ["contributions/valid/minimal/minimal_instruction.contribution.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/minimal_observation.contribution.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal/status.contribution.modification.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal_persistent/minimal_persistent.contribution.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
        ["contributions/valid/minimal_persistent/minimal_persistent.contribution.modification.json"] = [AuditWithoutTimeCommitted, VersionWithoutContribution],
    };

    /// <summary>
    /// Modification payloads whose <c>preceding_version_uid</c> value is an empty placeholder, which the CNF Robot suite replaces
    /// with the uid of the version it created before; XSD <c>NonEmptyToken</c> rejects the empty string, and the writer writes data
    /// as held.
    /// </summary>
    private static readonly HashSet<string> EmptyPrecedingVersionUidPlaceholder = new(StringComparer.Ordinal)
    {
        "contributions/valid/minimal/folder.contribution.modification.json",
        "contributions/valid/minimal/status.contribution.modification.json",
    };

    public static TheoryData<string> Compositions => CnfFixtures.Compositions;

    public static TheoryData<string> EhrStatuses => CnfFixtures.EhrStatuses;

    public static TheoryData<string> Contributions => CnfFixtures.Contributions;

    [Theory]
    [MemberData(nameof(Compositions))]
    public void GivenCompositionFixture_WhenWrittenAsXml_ThenItIsValidAgainstTheSchemas(string path)
    {
        ValidationErrors(Roots(path, "COMPOSITION")).ShouldBeEmpty(path);
    }

    [Theory]
    [MemberData(nameof(EhrStatuses))]
    public void GivenEhrStatusFixture_WhenWrittenAsXml_ThenItIsValidAgainstTheSchemas(string path)
    {
        ValidationErrors(Roots(path, "EHR_STATUS")).ShouldBeEmpty(path);
    }

    [Theory]
    [MemberData(nameof(Contributions))]
    public void GivenContributionPayloadFixture_WhenItsAuditAndVersionsAreWrittenAsXml_ThenOnlyTheListedServerAssignedAttributesAreMissing(string path)
    {
        string[] expected = ServerAssignedAttributesMissing.GetValueOrDefault(path) ?? [];

        var errors = ValidationErrors(ContributionRoots(path));

        errors.ShouldBe(expected, Case.Sensitive, path);
    }

    [Theory]
    [MemberData(nameof(Contributions))]
    public void GivenContributionPayloadFixture_WhenItsPrecedingVersionUidsAreInspected_ThenOnlyTheListedOnesHoldTheEmptyPlaceholder(string path)
    {
        var versions = ContributionRoots(path).Skip(1).ToList();
        versions.ForEach(FillServerAssignedAttributes);

        var placeholders = versions.Where(version => PrecedingVersionUid(version) is { Value: "" }).ToList();

        if (!EmptyPrecedingVersionUidPlaceholder.Contains(path))
        {
            placeholders.ShouldBeEmpty(path);
            return;
        }

        // The only schema diagnostic of each such version is the empty NonEmptyToken, located at preceding_version_uid/value.
        var version = placeholders.ShouldHaveSingleItem(path);
        var xml = OpenEhrXml.Serialize(version);
        var placeholder = xml.IndexOf(EmptyPrecedingVersionUidXml, StringComparison.Ordinal);
        placeholder.ShouldBeGreaterThan(0, path);
        // .NET reports an invalid simple value at the element's end tag: the 1-based position of the name in </value>.
        var position = xml.IndexOf("</value></preceding_version_uid>", placeholder, StringComparison.Ordinal) + "</".Length + 1;
        ItsXmlSchemas.Validate(xml).ShouldBe([EmptyNonEmptyToken.Replace("Error: ", $"Error at 1:{position}: ", StringComparison.Ordinal)], Case.Sensitive, path);
    }

    [Theory]
    [MemberData(nameof(Contributions))]
    public void GivenContributionPayloadFixture_WhenTheServerAssignedAttributesAndPlaceholdersAreFilledIn_ThenItsXmlHasNoSchemaDiagnostics(string path)
    {
        var roots = ContributionRoots(path);
        foreach (var root in roots)
        {
            FillServerAssignedAttributes(root);
            ReplaceEmptyPrecedingVersionUid(root);
        }

        var errors = ValidationErrors(roots);

        errors.ShouldBeEmpty(path);
    }

    [Fact]
    public void GivenTheListedDataExceptions_WhenComparedWithTheFixtures_ThenEachNamesAContributionFixture()
    {
        var contributions = Contributions.Select<object[], string>(row => (string)row[0]).ToList();

        ServerAssignedAttributesMissing.Keys.Except(contributions).ShouldBeEmpty();
        EmptyPrecedingVersionUidPlaceholder.Except(contributions).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Compositions))]
    [MemberData(nameof(EhrStatuses))]
    [MemberData(nameof(Contributions))]
    public void GivenFixture_WhenWrittenWithTheV1Profile_ThenOnlyTheNamespaceUriDiffersFromV2(string path)
    {
        foreach (var root in AllRoots(path))
        {
            var v2 = OpenEhrXml.Serialize(root);

            var v1 = OpenEhrXml.Serialize(root, OpenEhrXmlNamespace.V1);

            v1.ShouldBe(v2.Replace(OpenEhrXml.V2NamespaceUri, OpenEhrXml.V1NamespaceUri, StringComparison.Ordinal), path);
        }
    }

    /// <summary>Every error and warning for every root, without its line and position (the message is what is pinned).</summary>
    private static List<string> ValidationErrors(IEnumerable<object> roots) =>
        [.. roots.SelectMany(root => ItsXmlSchemas.Validate(OpenEhrXml.SerializeToUtf8Bytes(root))).Select(error => Location().Replace(error, string.Empty))];

    /// <summary>What the server sets when it commits a contribution, where the payload leaves it out.</summary>
    private static void FillServerAssignedAttributes(object root)
    {
        var commitTime = new DvDateTime { Value = "2020-01-01T00:00:00Z" };
        switch (root)
        {
            case AuditDetails audit:
                audit.TimeCommitted ??= commitTime;
                break;
            default:
                var version = RmTypeRegistry.TryGetByClrType(root.GetType(), out var info) ? info : throw new ArgumentException("not an RM type", nameof(root));
                var contribution = version.FindAttribute("contribution")!;
                contribution.Set(root, contribution.Get(root) ?? new ObjectRef { Namespace = "local", Type = "CONTRIBUTION", Id = new HierObjectId { Value = "c1" } });
                var commitAudit = (AuditDetails)version.FindAttribute("commit_audit")!.Get(root)!;
                commitAudit.TimeCommitted ??= commitTime;
                var uid = version.FindAttribute("uid")!;
                uid.Set(root, uid.Get(root) ?? new ObjectVersionId { Value = "8b4e0f4a-7e0c-4a6f-9c6e-0c1f1d2b3a4c::local::1" });
                break;
        }
    }

    /// <summary>What the CNF Robot suite substitutes for an empty <c>preceding_version_uid</c> placeholder: a real version uid.</summary>
    private static void ReplaceEmptyPrecedingVersionUid(object root)
    {
        if (PrecedingVersionUid(root) is { Value: "" } placeholder)
        {
            placeholder.Value = "0f0e0d0c-0b0a-4908-8706-050403020100::local::1";
        }
    }

    private static ObjectVersionId? PrecedingVersionUid(object root) =>
        RmTypeRegistry.TryGetByClrType(root.GetType(), out var info) && info.FindAttribute("preceding_version_uid") is { } attribute
            ? (ObjectVersionId?)attribute.Get(root)
            : null;

    private static IEnumerable<object> AllRoots(string path) =>
        path.StartsWith("contributions/", StringComparison.Ordinal) ? ContributionRoots(path)
        : path.StartsWith("ehr/", StringComparison.Ordinal) || path.StartsWith("query/data_load/ehrs/", StringComparison.Ordinal) ? Roots(path, "EHR_STATUS")
        : Roots(path, "COMPOSITION");

    private static List<object> Roots(string path, string rmTypeName)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));
        return [OpenEhrJson.Deserialize(input.RootElement.GetRawText(), rmTypeName)];
    }

    /// <summary>A REST contribution payload, not an RM CONTRIBUTION: its audit (first) and versions are the RM objects it carries.</summary>
    private static List<object> ContributionRoots(string path)
    {
        using var input = JsonDocument.Parse(CnfFixtures.ReadBytes(path));
        var roots = new List<object> { OpenEhrJson.Deserialize(input.RootElement.GetProperty("audit").GetRawText(), "AUDIT_DETAILS") };
        roots.AddRange(input.RootElement.GetProperty("versions").EnumerateArray().Select(version => OpenEhrJson.Deserialize(version.GetRawText(), "ORIGINAL_VERSION")));
        return roots;
    }

    [GeneratedRegex(@" at \d+:\d+(?=:)")]
    private static partial Regex Location();
}
