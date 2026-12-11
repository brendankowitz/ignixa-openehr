// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// <see cref="Guid.TryParseExact(string?, string?, out Guid)"/> takes a <c>0x</c> prefix or a <c>+</c> sign inside a
/// group of the 36-character form, so such a spelling parses to the UUID of a stored composition. None of them may name
/// that composition: the uid has one spelling, the hyphenated hex one. The composition is committed straight to the
/// store under a fixed UUID whose first group starts with <c>00</c> and whose second group starts with <c>00</c>, because
/// the server mints its own uids at random and a prefix or sign can only replace leading zeros.
/// </summary>
public sealed class UuidPrefixedSpellingTests
{
    private const string FixedUuid = "00abcdef-0034-4234-9234-123456789012";
    private const string NotAUuid =
        "preceding_version_uid does not name a versioned object of this server (its object id is not a UUID).";
    private const string NeitherVersionUidNorUuid =
        "uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly Guid CompositionUid = Guid.Parse(FixedUuid);
    private readonly ApplicationHarness _app = new();

    // The spellings the OBJECT_VERSION_ID and HIER_OBJECT_ID types accept; they refuse a "+" sign (not a UID character)
    // before the Application sees it, so a "+" can only reach it as a bare uid.
    public static TheoryData<string> Spellings() =>
        new(
            "0xabcdef-0034-4234-9234-123456789012",
            "0XABCDEF-0034-4234-9234-123456789012",
            "00abcdef-0x34-4234-9234-123456789012");

    public static TheoryData<string> BareSpellings() =>
        new(
            "0xabcdef-0034-4234-9234-123456789012",
            "0XABCDEF-0034-4234-9234-123456789012",
            "+0abcdef-0034-4234-9234-123456789012",
            "00abcdef-0x34-4234-9234-123456789012");

    [Theory]
    [MemberData(nameof(BareSpellings))]
    public void GivenAnAliasSpelling_WhenParsingWithTryParseExact_ThenItNamesTheFixedUuid(string spelling)
    {
        Guid.TryParseExact(spelling, "D", out Guid parsed).ShouldBeTrue();

        parsed.ShouldBe(CompositionUid);
    }

    [Fact]
    public async Task GivenTheFixedUuidInItsHyphenatedForm_WhenGettingTheComposition_ThenItIsReturned()
    {
        (EhrView ehr, _) = await SeedAsync();

        OpenEhrResult<VersionView> bare = await GetAsync(ehr.EhrId, FixedUuid);
        OpenEhrResult<VersionView> versioned = await GetAsync(ehr.EhrId, $"{FixedUuid}::test-system::1");

        bare.Value.Uid.Value.ShouldBe($"{FixedUuid}::test-system::1");
        versioned.Value.Uid.Value.ShouldBe($"{FixedUuid}::test-system::1");
    }

    [Theory]
    [MemberData(nameof(BareSpellings))]
    public async Task GivenAnAliasSpellingAsABareUid_WhenGettingTheComposition_ThenInvalid(string spelling)
    {
        (EhrView ehr, _) = await SeedAsync();

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, spelling);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NeitherVersionUidNorUuid]);
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task GivenAnAliasSpellingAsAVersionUidsObjectId_WhenGettingTheComposition_ThenNotFound(string spelling)
    {
        (EhrView ehr, _) = await SeedAsync();

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, $"{spelling}::test-system::1");

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe("The EHR has no composition with this uid.");
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task GivenAnAliasSpellingAsAVersionUidsObjectId_WhenGettingAVersionOfTheVersionedObject_ThenNotFound(string spelling)
    {
        (EhrView ehr, _) = await SeedAsync();

        OpenEhrResult<VersionView> result = await _app.GetVersion.HandleAsync(
            new GetVersionQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, CompositionUid, VersionUid(spelling), null),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe("The composition has no version with this uid.");
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task GivenAnAliasSpellingAsThePrecedingVersionUidsObjectId_WhenUpdatingTheComposition_ThenInvalidAndNothingIsCommitted(string spelling)
    {
        (EhrView ehr, _) = await SeedAsync();
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, CompositionUid, VersionUid(spelling), OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotAUuid]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task GivenAnAliasSpellingAsTheCompositionUid_WhenUpdatingTheComposition_ThenInvalidAndNothingIsCommitted(string spelling)
    {
        (EhrView ehr, ObjectVersionId first) = await SeedAsync();
        int commits = _app.UnitOfWork.Commits.Count;

        foreach (string uid in (string[])[spelling, $"{spelling}::test-system::1"])
        {
            Composition content = OpenEhrTestRm.Composition();
            content.Uid = uid.Contains("::", StringComparison.Ordinal) ? ObjectVersionId.Parse(uid) : HierObjectId.Parse(uid);

            OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
                new UpdateCompositionCommand(Tenant, ehr.EhrId, CompositionUid, first, content, AuditInput.Empty),
                CancellationToken.None);

            result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldContain("COMPOSITION.uid");
            _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        }
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task GivenAnAliasSpellingAsAnExtendedHierObjectIdRoot_WhenGettingTheComposition_ThenInvalid(string spelling)
    {
        (EhrView ehr, _) = await SeedAsync();

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, $"{spelling}::some.ext");

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NeitherVersionUidNorUuid]);
    }

    [Theory]
    [InlineData("0x")]
    [InlineData("0X")]
    [InlineData("+")]
    public async Task GivenAnAliasOfTheHyphenlessSpellingAsAnExtendedHierObjectIdRoot_WhenGettingTheComposition_ThenInvalid(string lead)
    {
        (EhrView ehr, _) = await SeedAsync();
        string root = lead + CompositionUid.ToString("N")[lead.Length..];

        OpenEhrResult<VersionView> result = await GetAsync(ehr.EhrId, $"{root}::some.ext");

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NeitherVersionUidNorUuid]);
    }

    private static ObjectVersionId VersionUid(string objectId) => ObjectVersionId.Create(objectId, OpenEhrTestRm.SystemId, 1);

    private async Task<(EhrView Ehr, ObjectVersionId First)> SeedAsync()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        CommitResult committed = await _app.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.CreateComposition(ehr.EhrId, CompositionUid, _app.Time.GetUtcNow().AddMinutes(1)),
            null,
            CancellationToken.None);
        committed.ShouldBeOfType<CommitResult.Committed>();
        return (ehr, OpenEhrTestRm.VersionId(CompositionUid, 1));
    }

    private Task<OpenEhrResult<VersionView>> GetAsync(Guid ehrId, string uidBasedId) =>
        _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehrId, uidBasedId, null), CancellationToken.None);
}
