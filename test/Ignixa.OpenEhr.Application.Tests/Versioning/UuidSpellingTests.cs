// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// A version uid's object id is accepted only as the hyphenated 36-character UUID (in either letter case), so the
/// hyphenless 32-digit spelling of an existing object cannot alias it on a read or a write.
/// </summary>
public sealed class UuidSpellingTests
{
    private const string NotAUuid =
        "preceding_version_uid does not name a versioned object of this server (its object id is not a UUID).";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    public static TheoryData<bool> Cases() => new() { false, true };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenAVersionUidWithAHyphenlessObjectId_WhenGettingAVersionOfTheVersionedObject_ThenNotFound(bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.GetVersion.HandleAsync(
            new GetVersionQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, Guid.Parse(first.Uid.ObjectIdPart), Hyphenless(first.Uid, upper), null),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe("The composition has no version with this uid.");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenAVersionUidWithAHyphenatedObjectIdInEitherCase_WhenGettingAVersionOfTheVersionedObject_ThenThatVersionIsReturned(bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId spelled = upper ? ApplicationHarness.WithUpperCaseObjectId(first.Uid) : first.Uid;

        OpenEhrResult<VersionView> result = await _app.GetVersion.HandleAsync(
            new GetVersionQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, Guid.Parse(first.Uid.ObjectIdPart), spelled, null),
            CancellationToken.None);

        result.Value.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenAPrecedingVersionUidWithAHyphenlessObjectId_WhenUpdatingAComposition_ThenInvalidAndNothingIsCommitted(bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), Hyphenless(first.Uid, upper), OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotAUuid]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenAPrecedingVersionUidWithAHyphenatedObjectIdInEitherCase_WhenUpdatingAComposition_ThenTheNextVersionIsCommitted(bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId spelled = upper ? ApplicationHarness.WithUpperCaseObjectId(first.Uid) : first.Uid;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), spelled, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        result.Value.Uid.Value.ShouldBe($"{first.Uid.ObjectIdPart}::ignixa-openehr::2");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenAPrecedingVersionUidWithAHyphenlessObjectId_WhenDeletingAComposition_ThenInvalidAndNothingIsCommitted(bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, Hyphenless(first.Uid, upper), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotAUuid]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenAPrecedingVersionUidWithAHyphenlessObjectId_WhenUpdatingTheEhrStatus_ThenInvalidAndNothingIsCommitted(bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, Hyphenless(ehr.EhrStatus.Uid, upper), OpenEhrTestRm.EhrStatus(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotAUuid]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenAPrecedingVersionUidWithAHyphenlessObjectId_WhenCommittingAContribution_ThenInvalidForThatVersionAndNothingIsCommitted(bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(OpenEhrTestRm.Composition(), Hyphenless(first.Uid, upper), ApplicationHarness.ChangeType("251"))],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([$"versions[0]: {NotAUuid}"]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private static ObjectVersionId Hyphenless(ObjectVersionId uid, bool upper)
    {
        string objectId = Guid.Parse(uid.ObjectIdPart).ToString("N");
        return ObjectVersionId.Create(upper ? objectId.ToUpperInvariant() : objectId, uid.CreatingSystemId, uid.TrunkVersion);
    }
}
