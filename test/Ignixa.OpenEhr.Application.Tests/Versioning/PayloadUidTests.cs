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
/// ITS-REST: content sent to update a versioned object may carry a uid, but it must name that object (the object id of
/// an OBJECT_VERSION_ID, or a HIER_OBJECT_ID that is the object's bare UUID, with no extension). The server replaces it
/// with the new version uid.
/// </summary>
public sealed class PayloadUidTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly Guid Elsewhere = Guid.Parse("5d0c2a8e-2f61-4b55-9a1e-7f3b9c4d2e10");
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenCompositionUidNamingAnotherObject_WhenUpdatingComposition_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateCompositionAsync(ehr, first, WithUid(OpenEhrTestRm.Composition(), $"{Elsewhere:D}::ignixa-openehr::1"));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldContain("COMPOSITION.uid");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [InlineData("{0}::ignixa-openehr::1")]
    [InlineData("{0}::another-system::7")]
    [InlineData("{0}")]
    public async Task GivenCompositionUidNamingTheTargetObject_WhenUpdatingComposition_ThenTheServerUidReplacesIt(string format)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        string uid = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, first.Uid.ObjectIdPart.ToUpperInvariant());

        OpenEhrResult<VersionView> result = await UpdateCompositionAsync(ehr, first, WithUid(OpenEhrTestRm.Composition(), uid));

        result.Value.Data.ShouldBeOfType<Composition>().Uid!.Value.ShouldBe($"{first.Uid.ObjectIdPart}::ignixa-openehr::2");
    }

    [Theory]
    [InlineData("{0}::ignixa-openehr::1", false)]
    [InlineData("{0}::ignixa-openehr::1", true)]
    [InlineData("{0}", false)]
    [InlineData("{0}", true)]
    public async Task GivenCompositionUidNamingTheTargetObjectWithAHyphenlessUuid_WhenUpdatingComposition_ThenInvalidAndNothingIsCommitted(
        string format, bool upper)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;
        string objectId = Guid.Parse(first.Uid.ObjectIdPart).ToString("N");
        string uid = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, upper ? objectId.ToUpperInvariant() : objectId);

        OpenEhrResult<VersionView> result = await UpdateCompositionAsync(ehr, first, WithUid(OpenEhrTestRm.Composition(), uid));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["COMPOSITION.uid does not name the versioned object being updated."]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionUidOfTheTargetWithAnExtension_WhenUpdatingComposition_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateCompositionAsync(
            ehr, first, WithUid(OpenEhrTestRm.Composition(), $"{first.Uid.ObjectIdPart}::some-extension"));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldContain("COMPOSITION.uid");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionUidOfTheTargetWithAnExtension_WhenUpdatingThroughAContribution_ThenInvalidForThatVersion()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(
                        WithUid(OpenEhrTestRm.Composition(), $"{first.Uid.ObjectIdPart}::some-extension"), first.Uid, ApplicationHarness.ChangeType("251")),
                ],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[0]: COMPOSITION.uid");
    }

    [Fact]
    public async Task GivenEhrStatusUidOfTheStatusWithAnExtension_WhenUpdatingEhrStatus_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(
                Tenant, ehr.EhrId, ehr.EhrStatus.Uid, WithUid(OpenEhrTestRm.EhrStatus(), $"{ehr.EhrStatus.Uid.ObjectIdPart}::some-extension"), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldContain("EHR_STATUS.uid");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenPrecedingVersionOfAnotherObjectAndAMatchingUid_WhenUpdatingComposition_ThenVersionConflict()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView other = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), other.Uid, WithUid(OpenEhrTestRm.Composition(), first.Uid.Value!), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenCompositionUidNamingAnotherObject_WhenUpdatingThroughAContribution_ThenInvalidForThatVersion()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
                    new ContributionVersionInput(
                        WithUid(OpenEhrTestRm.Composition(), $"{Elsewhere:D}::ignixa-openehr::1"), first.Uid, ApplicationHarness.ChangeType("251")),
                ],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[1]: ");
    }

    [Fact]
    public async Task GivenEhrStatusUidNamingAnotherObject_WhenUpdatingEhrStatus_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(
                Tenant, ehr.EhrId, ehr.EhrStatus.Uid, WithUid(OpenEhrTestRm.EhrStatus(), $"{Elsewhere:D}::ignixa-openehr::1"), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldContain("EHR_STATUS.uid");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusUidNamingTheStatus_WhenUpdatingEhrStatus_ThenTheServerUidReplacesIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, WithUid(OpenEhrTestRm.EhrStatus(), ehr.EhrStatus.Uid.Value!), AuditInput.Empty),
            CancellationToken.None);

        result.Value.Data.ShouldBeOfType<EhrStatus>().Uid!.Value.ShouldBe($"{ehr.EhrStatus.Uid.ObjectIdPart}::ignixa-openehr::2");
    }

    [Fact]
    public async Task GivenPrecedingVersionOfAnotherObjectAndAMatchingUid_WhenUpdatingEhrStatus_ThenVersionConflict()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(
                Tenant, ehr.EhrId, composition.Uid, WithUid(OpenEhrTestRm.EhrStatus(), ehr.EhrStatus.Uid.Value!), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    private static T WithUid<T>(T content, string uid)
        where T : Locatable
    {
        content.Uid = uid.Split("::").Length == 3 ? ObjectVersionId.Parse(uid) : HierObjectId.Parse(uid);
        return content;
    }

    private Task<OpenEhrResult<VersionView>> UpdateCompositionAsync(EhrView ehr, VersionView preceding, Composition composition) =>
        _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(preceding.Uid.ObjectIdPart), preceding.Uid, composition, AuditInput.Empty),
            CancellationToken.None);
}
