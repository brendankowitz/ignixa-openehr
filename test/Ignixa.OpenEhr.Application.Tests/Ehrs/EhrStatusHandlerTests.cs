// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Ehrs;

public sealed class EhrStatusHandlerTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenEhr_WhenUpdatingStatus_ThenVersionTwoFollowsVersionOne()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Advance(TimeSpan.FromMinutes(1));

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(name: "Changed"));

        VersionView version = result.Value;
        string objectId = ehr.EhrStatus.Uid.ObjectIdPart;
        version.Uid.Value.ShouldBe($"{objectId}::ignixa-openehr::2");
        version.PrecedingVersionUid!.Value.ShouldBe($"{objectId}::ignixa-openehr::1");
        version.Data.ShouldBeOfType<EhrStatus>().Uid!.Value.ShouldBe($"{objectId}::ignixa-openehr::2");
        VersionViewAssertions.ShouldHaveAudit(version, "Ignixa openEHR", null, "251", "modification");
        version.LifecycleState.ShouldBe("532");
        (await GetStatusAsync(ehr.EhrId)).Value.Data.ShouldBeOfType<EhrStatus>().Name!.Value.ShouldBe("Changed");
    }

    [Fact]
    public async Task GivenStatusWithSubject_WhenUpdatingToAnotherSubject_ThenSubjectLinkMoves()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "old")));

        (await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "new")))).IsSuccess.ShouldBeTrue();

        (await BySubjectAsync(new SubjectKey("patients", "new"))).Value.EhrId.ShouldBe(ehr.EhrId);
        (await BySubjectAsync(new SubjectKey("patients", "old"))).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenSubjectOfAnotherEhr_WhenUpdatingStatusToIt_ThenAlreadyExists()
    {
        await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "taken")));
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await UpdateAsync(
            ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "taken")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
        (await GetStatusAsync(ehr.EhrId)).Value.Uid.TrunkVersion.ShouldBe(1);
    }

    [Fact]
    public async Task GivenStatusWithoutSubject_WhenUpdatingStatus_ThenInvalidAndNoNewVersion()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Subject = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, status);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["EHR_STATUS.subject is mandatory."]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await GetStatusAsync(ehr.EhrId)).Value.Uid.TrunkVersion.ShouldBe(1);
    }

    [Fact]
    public async Task GivenStatusWithoutSubjectWithAWrongUidAndAMissingName_WhenUpdatingStatus_ThenOnlyTheUidAndSubjectErrorsAreReportedAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView otherObject = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Subject = null;
        status.Uid = ObjectVersionId.Parse(otherObject.Uid.Value!);
        status.Name = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, status);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
        [
            "EHR_STATUS.uid does not name the versioned object being updated.",
            "EHR_STATUS.subject is mandatory.",
        ]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await GetStatusAsync(ehr.EhrId)).Value.Uid.TrunkVersion.ShouldBe(1);
    }

    [Fact]
    public async Task GivenStalePrecedingVersion_WhenUpdatingStatus_ThenVersionConflictCarriesLatest()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView second = (await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus())).Value;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus());

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(second.Uid.Value);
    }

    [Fact]
    public async Task GivenPrecedingVersionOfAnotherObject_WhenUpdatingStatus_ThenVersionConflictCarriesLatest()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, composition.Uid, OpenEhrTestRm.EhrStatus());

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenUpperCaseObjectIdInPrecedingVersion_WhenUpdatingStatus_ThenVersionTwoFollowsVersionOne()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await UpdateAsync(
            ehr.EhrId, ApplicationHarness.WithUpperCaseObjectId(ehr.EhrStatus.Uid), OpenEhrTestRm.EhrStatus());

        result.Value.Uid.TrunkVersion.ShouldBe(2);
        result.Value.PrecedingVersionUid!.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenUpperCaseObjectIdInVersionUid_WhenGettingStatus_ThenThatVersionIsReturned()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await GetStatusAsync(ehr.EhrId, ApplicationHarness.WithUpperCaseObjectId(ehr.EhrStatus.Uid));

        result.Value.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenBranchPrecedingVersion_WhenUpdatingStatus_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        ObjectVersionId branch = ObjectVersionId.Parse($"{ehr.EhrStatus.Uid.ObjectIdPart}::ignixa-openehr::1.1.1");

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, branch, OpenEhrTestRm.EhrStatus());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenUnknownEhr_WhenUpdatingStatus_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("0f8a3a43-60c7-4a25-9b4b-2a6b6b1bd4f9");

        OpenEhrResult<VersionView> result = await UpdateAsync(
            ehrId, OpenEhrTestRm.VersionId(Guid.Parse("a3c2f4e1-5b7d-4f6a-8e9c-0d1b2a3c4e5f"), 1), OpenEhrTestRm.EhrStatus());

        result.Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenNotModifiableStatus_WhenUpdatingStatus_ThenItIsAllowed()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(isModifiable: false));

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus());

        result.IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData("249")]
    [InlineData("523")]
    public async Task GivenChangeTypeContradictingUpdate_WhenUpdatingStatus_ThenInvalid(string code)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(), ApplicationHarness.ChangeType(code)),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldContain("change_type contradicts an update.");
    }

    [Fact]
    public async Task GivenTwoStatusVersions_WhenGettingByVersionAndAtTime_ThenTheMatchingVersionIsReturned()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Advance(TimeSpan.FromMinutes(10));
        VersionView second = (await UpdateAsync(ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus())).Value;

        (await GetStatusAsync(ehr.EhrId)).Value.Uid.Value.ShouldBe(second.Uid.Value);
        (await GetStatusAsync(ehr.EhrId, versionUid: ehr.EhrStatus.Uid)).Value.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
        (await GetStatusAsync(ehr.EhrId, atTime: ehr.TimeCreated.AddMinutes(5))).Value.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
        (await GetStatusAsync(ehr.EhrId, atTime: ehr.TimeCreated.AddMinutes(10))).Value.Uid.Value.ShouldBe(second.Uid.Value);
        (await GetStatusAsync(ehr.EhrId, atTime: ehr.TimeCreated.AddSeconds(-1))).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenVersionUidAndTime_WhenGettingStatus_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await GetStatusAsync(ehr.EhrId, ehr.EhrStatus.Uid, ehr.TimeCreated);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenVersionUidOfAComposition_WhenGettingStatus_ThenNotFound()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView composition = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await GetStatusAsync(ehr.EhrId, composition.Uid);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenUnknownEhr_WhenGettingStatus_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("0f8a3a43-60c7-4a25-9b4b-2a6b6b1bd4f9");

        (await GetStatusAsync(ehrId)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    private Task<OpenEhrResult<VersionView>> UpdateAsync(Guid ehrId, ObjectVersionId preceding, EhrStatus status) =>
        _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehrId, preceding, status, AuditInput.Empty), CancellationToken.None);

    private Task<OpenEhrResult<VersionView>> GetStatusAsync(
        Guid ehrId, ObjectVersionId? versionUid = null, DateTimeOffset? atTime = null) =>
        _app.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(Tenant, ehrId, versionUid, atTime), CancellationToken.None);

    private Task<OpenEhrResult<EhrView>> BySubjectAsync(SubjectKey subject) =>
        _app.GetEhrBySubject.HandleAsync(new GetEhrBySubjectQuery(Tenant, subject), CancellationToken.None);
}