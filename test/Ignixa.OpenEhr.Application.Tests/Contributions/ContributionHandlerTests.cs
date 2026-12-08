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

namespace Ignixa.OpenEhr.Application.Tests.Contributions;

public sealed class ContributionHandlerTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenCreateUpdateAndDelete_WhenCommittingContribution_ThenAllVersionsAreCommittedTogether()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "A");
        VersionView b = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "B");
        Composition created = OpenEhrTestRm.Composition("C");

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(created, null, Audit("249")),
            new ContributionVersionInput(OpenEhrTestRm.Composition("A2"), a.Uid, Audit("251")),
            new ContributionVersionInput(null, b.Uid, Audit("523")));

        ContributionView contribution = result.Value;
        contribution.EhrId.ShouldBe(ehr.EhrId);
        contribution.Versions.Count.ShouldBe(3);
        contribution.Versions.ShouldAllBe(v => v.Kind == VersionedObjectKind.Composition);
        contribution.Versions[0].Uid.TrunkVersion.ShouldBe(1);
        created.Uid.ShouldBeNull();
        contribution.Versions[1].Uid.Value.ShouldBe($"{a.Uid.ObjectIdPart}::ignixa-openehr::2");
        contribution.Versions[2].Uid.Value.ShouldBe($"{b.Uid.ObjectIdPart}::ignixa-openehr::2");
        (await GetCompositionAsync(ehr.EhrId, contribution.Versions[0].Uid.ObjectIdPart)).Value.Data
            .ShouldBeOfType<Composition>().Name!.Value.ShouldBe("C");
        VersionView a2 = (await GetCompositionAsync(ehr.EhrId, a.Uid.ObjectIdPart)).Value;
        a2.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("A2");
        a2.ContributionUid.ShouldBe(contribution.Uid);
        (await GetCompositionAsync(ehr.EhrId, b.Uid.ObjectIdPart)).Value.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenCommittedContribution_WhenGettingIt_ThenAuditAndVersionRefsAreReturned()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ContributionView committed = (await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249")),
            new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), ehr.EhrStatus.Uid, Audit("251")),
            new ContributionVersionInput(OpenEhrTestRm.Composition(), a.Uid, Audit("252")))).Value;

        OpenEhrResult<ContributionView> result = await _app.GetContribution.HandleAsync(
            new GetContributionQuery(Tenant, ehr.EhrId, committed.Uid), CancellationToken.None);

        result.Value.Uid.ShouldBe(committed.Uid);
        result.Value.EhrId.ShouldBe(ehr.EhrId);
        result.Value.Versions.Select(v => (v.Uid.Value, v.Kind)).ShouldBe(committed.Versions.Select(v => (v.Uid.Value, v.Kind)));
        result.Value.Versions.Select(v => v.Kind).ShouldBe([VersionedObjectKind.Composition, VersionedObjectKind.EhrStatus, VersionedObjectKind.Composition]);
        result.Value.Audit.ChangeType!.DefiningCode!.CodeString.ShouldBe("249");
    }

    [Fact]
    public async Task GivenNoContributionAuditInput_WhenCommitting_ThenContributionAuditTakesServerDefaults()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        _app.Time.Now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, 5, TimeSpan.Zero);

        ContributionView contribution = (await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249")))).Value;

        contribution.Audit.SystemId.ShouldBe("ignixa-openehr");
        contribution.Audit.TimeCommitted!.Value.ShouldBe("2026-12-07T12:00:00.005+00:00");
        contribution.Audit.ChangeType!.Value.ShouldBe("creation");
        contribution.Audit.ChangeType.DefiningCode!.CodeString.ShouldBe("249");
        contribution.Audit.Committer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Ignixa openEHR");
    }

    [Fact]
    public async Task GivenCommittedContribution_WhenCommittingAndGettingIt_ThenTimeCommittedIsTheCommitInstant()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var commitTime = new DateTimeOffset(2026, 12, 7, 12, 0, 0, 5, TimeSpan.Zero);
        _app.Time.Now = commitTime;

        ContributionView committed = (await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249")))).Value;
        ContributionView read = (await _app.GetContribution.HandleAsync(
            new GetContributionQuery(Tenant, ehr.EhrId, committed.Uid), CancellationToken.None)).Value;

        committed.TimeCommitted.ShouldBe(commitTime);
        read.TimeCommitted.ShouldBe(commitTime);
    }

    [Fact]
    public async Task GivenContributionAuditChangeType_WhenCommitting_ThenItIsKeptWithCanonicalRubric()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var audit = new AuditInput(
            Committer: new PartyIdentified { Name = "Integration" },
            ChangeType: ApplicationHarness.OpenEhrCoded("251", "MOD"));

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, [new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249"))], audit),
            CancellationToken.None);

        result.Value.Audit.ChangeType!.Value.ShouldBe("modification");
        result.Value.Audit.ChangeType.DefiningCode!.CodeString.ShouldBe("251");
        result.Value.Audit.Committer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Integration");
    }

    [Fact]
    public async Task GivenUpperCaseObjectIdsInPrecedingVersions_WhenCommittingContribution_ThenEachVersionFollowsItsLatest()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "A");
        VersionView b = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "B");

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition("A2"), ApplicationHarness.WithUpperCaseObjectId(a.Uid), Audit("251")),
            new ContributionVersionInput(null, ApplicationHarness.WithUpperCaseObjectId(b.Uid), Audit("523")),
            new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), ApplicationHarness.WithUpperCaseObjectId(ehr.EhrStatus.Uid), Audit("251")));

        result.Value.Versions.Select(v => v.Uid.Value).ShouldBe([
            $"{a.Uid.ObjectIdPart}::ignixa-openehr::2",
            $"{b.Uid.ObjectIdPart}::ignixa-openehr::2",
            $"{ehr.EhrStatus.Uid.ObjectIdPart}::ignixa-openehr::2"]);
        (await GetCompositionAsync(ehr.EhrId, a.Uid.ObjectIdPart)).Value.PrecedingVersionUid!.Value.ShouldBe(a.Uid.Value);
    }

    [Fact]
    public async Task GivenSecondVersionConflicting_WhenCommittingContribution_ThenNothingIsStored()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "A");
        VersionView b = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "B");
        VersionView b2 = await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, b.Uid);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition("A2"), a.Uid, Audit("251")),
            new ContributionVersionInput(OpenEhrTestRm.Composition("B3"), b.Uid, Audit("251")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(b2.Uid.Value);
        (await GetCompositionAsync(ehr.EhrId, a.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(a.Uid.Value);
        (await GetCompositionAsync(ehr.EhrId, b.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(b2.Uid.Value);
    }

    [Fact]
    public async Task GivenSecondVersionRejectedByTheStore_WhenCommittingContribution_ThenTheFirstVersionedObjectIsAbsent()
    {
        await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "taken")));
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition created = OpenEhrTestRm.Composition("C");

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(created, null, Audit("249")),
            new ContributionVersionInput(OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "taken")), ehr.EhrStatus.Uid, Audit("251")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
        Guid attempted = _app.UnitOfWork.Commits[^1].Versions[0].VersionedObjectUid;
        (await GetCompositionAsync(ehr.EhrId, attempted.ToString("D"))).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(Tenant, ehr.EhrId, null, null), CancellationToken.None))
            .Value.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenTwoVersionsOfTheSameObject_WhenCommittingContribution_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), a.Uid, Audit("251")),
            new ContributionVersionInput(null, ObjectVersionId.Parse($"{a.Uid.ObjectIdPart.ToUpperInvariant()}::ignixa-openehr::1"), Audit("523")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await GetCompositionAsync(ehr.EhrId, a.Uid.ObjectIdPart)).Value.Uid.Value.ShouldBe(a.Uid.Value);
    }

    [Fact]
    public async Task GivenTwoVersionsOfTheSameObjectOneWithAnUnknownChangeType_WhenCommittingContribution_ThenInvalidReportsBoth()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), a.Uid, Audit("251")),
            new ContributionVersionInput(OpenEhrTestRm.Composition(), a.Uid, Audit("253")));

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors[0].ShouldStartWith("versions[1]: change_type");
        errors[1].ShouldStartWith("versions[1]: its versioned object is already changed by versions[0]");
    }

    [Fact]
    public async Task GivenNoVersions_WhenCommittingContribution_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        (await CommitAsync(ehr.EhrId)).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenSeveralInvalidVersions_WhenCommittingContribution_ThenEveryErrorIsReported()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, AuditInput.Empty),
            new ContributionVersionInput(OpenEhrTestRm.Composition(), a.Uid, Audit("253")),
            new ContributionVersionInput(OpenEhrTestRm.Composition(), a.Uid, Audit("249")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.Count.ShouldBe(3);
    }

    [Fact]
    public async Task GivenVersionShapesThatContradictTheirChangeType_WhenCommittingContribution_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), null, Audit("249"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(null, null, Audit("249"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("251"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(null, a.Uid, Audit("251"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(null, null, Audit("523"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), a.Uid, Audit("666"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenEhrStatusTargets_WhenDeletingOrWritingCompositionDataToIt_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView a = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(null, ehr.EhrStatus.Uid, Audit("523"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), ehr.EhrStatus.Uid, Audit("251"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        (await CommitAsync(ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), a.Uid, Audit("251"))))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenLifecycleOnContributionAudit_WhenCommitting_ThenInvalid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249"))],
                new AuditInput(LifecycleState: ApplicationHarness.OpenEhrCoded("532", "complete"))),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenNotModifiableEhr_WhenCommittingCompositionVersion_ThenNotModifiable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(isModifiable: false));

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249")));

        result.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
    }

    [Fact]
    public async Task GivenEhrStatusVersion_WhenCommittingContribution_ThenSubjectLinkMoves()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant, OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "old")));

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "new")), ehr.EhrStatus.Uid, Audit("251")));

        result.Value.Versions.ShouldHaveSingleItem().Kind.ShouldBe(VersionedObjectKind.EhrStatus);
        (await _app.GetEhrBySubject.HandleAsync(new GetEhrBySubjectQuery(Tenant, new SubjectKey("patients", "new")), CancellationToken.None))
            .Value.EhrId.ShouldBe(ehr.EhrId);
    }

    [Fact]
    public async Task GivenUnknownEhr_WhenCommittingOrGettingContribution_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("0f8a3a43-60c7-4a25-9b4b-2a6b6b1bd4f9");

        (await CommitAsync(ehrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249"))))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
        (await _app.GetContribution.HandleAsync(new GetContributionQuery(Tenant, ehrId, Guid.NewGuid()), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenContributionOfEhrA_WhenGettingItThroughEhrB_ThenNotFound()
    {
        EhrView ehrA = await _app.CreateEhrAsync(Tenant);
        EhrView ehrB = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await _app.GetContribution.HandleAsync(
            new GetContributionQuery(Tenant, ehrB.EhrId, ehrA.EhrStatus.ContributionUid), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    private static AuditInput Audit(string changeType) => ApplicationHarness.ChangeType(changeType);

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        _app.CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);

    private Task<OpenEhrResult<VersionView>> GetCompositionAsync(Guid ehrId, string uidBasedId) =>
        _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehrId, uidBasedId, null), CancellationToken.None);
}