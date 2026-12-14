// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Ehrs;

public sealed class CreateEhrHandlerTests
{
    private const string SubjectMissing = "EHR_STATUS.subject is mandatory.";
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenNoStatus_WhenCreatingEhr_ThenDefaultStatusIsVersionOneOfANewObject()
    {
        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, null, AuditInput.Empty), CancellationToken.None);

        EhrView ehr = result.Value;
        ehr.EhrId.ShouldNotBe(Guid.Empty);
        ehr.SystemId.ShouldBe("ignixa-openehr");
        ehr.TimeCreated.ShouldBe(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        ehr.EhrStatus.Uid.CreatingSystemId.ShouldBe("ignixa-openehr");
        ehr.EhrStatus.Uid.TrunkVersion.ShouldBe(1);
        Guid.TryParse(ehr.EhrStatus.Uid.ObjectIdPart, out _).ShouldBeTrue();
        ehr.EhrStatus.Uid.ObjectIdPart.ShouldBe(Guid.Parse(ehr.EhrStatus.Uid.ObjectIdPart).ToString("D"));
        ehr.EhrStatus.PrecedingVersionUid.ShouldBeNull();
        ehr.EhrStatus.LifecycleState.ShouldBe("532");
        EhrStatus status = ehr.EhrStatus.Data.ShouldBeOfType<EhrStatus>();
        status.IsQueryable.ShouldBeTrue();
        status.IsModifiable.ShouldBeTrue();
        status.Subject.ShouldBeOfType<PartySelf>().ExternalRef.ShouldBeNull();
        status.ArchetypeNodeId.ShouldBe("openEHR-EHR-EHR_STATUS.generic.v1");
        status.Name!.Value.ShouldBe("EHR Status");
        status.Uid.ShouldBeOfType<ObjectVersionId>().Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenNoStatus_WhenCreatingEhr_ThenStoredStatusUidIsTheVersionUid()
    {
        EhrView ehr = await _app.CreateEhrAsync(ApplicationHarness.TenantA);

        OpenEhrResult<EhrView> read = await _app.GetEhr.HandleAsync(
            new GetEhrQuery(ApplicationHarness.TenantA, ehr.EhrId), CancellationToken.None);

        read.Value.EhrStatus.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
        read.Value.EhrStatus.Data.ShouldBeOfType<EhrStatus>().Uid!.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
        read.Value.SystemId.ShouldBe("ignixa-openehr");
        read.Value.TimeCreated.ShouldBe(ehr.TimeCreated);
    }

    [Fact]
    public async Task GivenNoAuditInput_WhenCreatingEhr_ThenAuditTakesServerDefaults()
    {
        _app.Time.Now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, 123, TimeSpan.Zero);

        EhrView ehr = await _app.CreateEhrAsync(ApplicationHarness.TenantA);

        AuditDetails audit = ehr.EhrStatus.CommitAudit;
        audit.SystemId.ShouldBe("ignixa-openehr");
        audit.TimeCommitted!.Value.ShouldBe("2026-12-07T10:00:00.123+00:00");
        audit.ChangeType!.Value.ShouldBe("creation");
        audit.ChangeType.DefiningCode!.CodeString.ShouldBe("249");
        audit.ChangeType.DefiningCode.TerminologyId!.Value.ShouldBe("openehr");
        audit.Committer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Ignixa openEHR");
        audit.Description.ShouldBeNull();
        ehr.EhrStatus.TimeCommitted.ShouldBe(new DateTimeOffset(2026, 12, 7, 10, 0, 0, 123, TimeSpan.Zero));
    }

    [Fact]
    public async Task GivenTenantWithOwnSystemId_WhenCreatingEhr_ThenUidsAndAuditUseIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(ApplicationHarness.TenantB);

        ehr.SystemId.ShouldBe(ApplicationHarness.SystemIdB);
        ehr.EhrStatus.Uid.CreatingSystemId.ShouldBe(ApplicationHarness.SystemIdB);
        ehr.EhrStatus.CommitAudit.SystemId.ShouldBe(ApplicationHarness.SystemIdB);
    }

    [Fact]
    public async Task GivenAnId_WhenCreatingEhrWithId_ThenEhrHasThatId()
    {
        var ehrId = Guid.Parse("7d44b88c-4199-4bad-97dc-d78268e01398");

        OpenEhrResult<EhrView> result = await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(ApplicationHarness.TenantA, ehrId, null, AuditInput.Empty), CancellationToken.None);

        result.Value.EhrId.ShouldBe(ehrId);
        (await _app.GetEhr.HandleAsync(new GetEhrQuery(ApplicationHarness.TenantA, ehrId), CancellationToken.None))
            .Value.EhrId.ShouldBe(ehrId);
    }

    [Fact]
    public async Task GivenExistingEhrId_WhenCreatingEhrWithId_ThenAlreadyExists()
    {
        var ehrId = Guid.Parse("7d44b88c-4199-4bad-97dc-d78268e01398");
        await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(ApplicationHarness.TenantA, ehrId, null, AuditInput.Empty), CancellationToken.None);

        OpenEhrResult<EhrView> result = await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(ApplicationHarness.TenantA, ehrId, null, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
    }

    [Fact]
    public async Task GivenEmptyEhrId_WhenCreatingEhrWithId_ThenInvalid()
    {
        OpenEhrResult<EhrView> result = await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(ApplicationHarness.TenantA, Guid.Empty, null, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenSubjectWithAnEhr_WhenCreatingAnotherEhrForIt_ThenAlreadyExists()
    {
        var subject = new SubjectKey("patients", "p-1");
        await _app.CreateEhrAsync(ApplicationHarness.TenantA, OpenEhrTestRm.EhrStatus(subject));

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, OpenEhrTestRm.EhrStatus(subject), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
    }

    [Fact]
    public async Task GivenStatusWithoutSubject_WhenCreatingEhr_ThenInvalidAndNothingIsCommitted()
    {
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Subject = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([SubjectMissing]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        status.Subject.ShouldBeNull();
    }

    [Fact]
    public async Task GivenStatusWithoutSubject_WhenCreatingEhrWithId_ThenInvalidNothingIsCommittedAndTheIdIsNotTaken()
    {
        var ehrId = Guid.Parse("7d44b88c-4199-4bad-97dc-d78268e01398");
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Subject = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<EhrView> result = await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(ApplicationHarness.TenantA, ehrId, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([SubjectMissing]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _app.GetEhr.HandleAsync(new GetEhrQuery(ApplicationHarness.TenantA, ehrId), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.EhrNotFound>();
        (await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(ApplicationHarness.TenantA, ehrId, OpenEhrTestRm.EhrStatus(), AuditInput.Empty), CancellationToken.None))
            .Value.EhrId.ShouldBe(ehrId);
    }

    [Fact]
    public async Task GivenStatusWithoutArchetypeNodeIdOrName_WhenCreatingEhr_ThenUnprocessableListsBoth()
    {
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.ArchetypeNodeId = null;
        status.Name = null;

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenSubjectExternalRefWithoutNamespace_WhenCreatingEhr_ThenUnprocessable()
    {
        EhrStatus status = OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "p-1"));
        status.Subject!.ExternalRef!.Namespace = null;

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>();
    }

    [Fact]
    public async Task GivenAuditOverrides_WhenCreatingEhr_ThenCommitterDescriptionAndLifecycleAreKept()
    {
        var audit = new AuditInput(
            Committer: new PartyIdentified { Name = "Dr Who" },
            Description: new DvText { Value = "initial" },
            ChangeType: ApplicationHarness.OpenEhrCoded("249", "CREATION!"),
            LifecycleState: ApplicationHarness.OpenEhrCoded("553", "incomplete"));

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, null, audit), CancellationToken.None);

        VersionViewAssertions.ShouldHaveAudit(result.Value.EhrStatus, "Dr Who", "initial", "249", "creation");
        result.Value.EhrStatus.LifecycleState.ShouldBe("553");
    }

    [Theory]
    [InlineData("250")]
    [InlineData("251")]
    [InlineData("523")]
    public async Task GivenChangeTypeContradictingCreate_WhenCreatingEhr_ThenInvalidAndNothingStored(string code)
    {
        var ehrId = Guid.Parse("7d44b88c-4199-4bad-97dc-d78268e01398");

        OpenEhrResult<EhrView> result = await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(ApplicationHarness.TenantA, ehrId, null, ApplicationHarness.ChangeType(code)),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldContain("change_type contradicts a create.");
        (await _app.GetEhr.HandleAsync(new GetEhrQuery(ApplicationHarness.TenantA, ehrId), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.EhrNotFound>();
    }

    [Fact]
    public async Task GivenChangeTypeFromAnotherTerminology_WhenCreatingEhr_ThenInvalid()
    {
        var changeType = new DvCodedText
        {
            Value = "creation",
            DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "local" }, CodeString = "249" },
        };

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, null, new AuditInput(ChangeType: changeType)),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Theory]
    [InlineData("523")]
    [InlineData("531")]
    public async Task GivenLifecycleNotAllowedForCreate_WhenCreatingEhr_ThenInvalid(string code)
    {
        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(ApplicationHarness.TenantA, null, new AuditInput(LifecycleState: ApplicationHarness.OpenEhrCoded(code, "x"))),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }

    [Fact]
    public async Task GivenNewEhr_WhenReadingItsContribution_ThenItHoldsTheStatusVersion()
    {
        EhrView ehr = await _app.CreateEhrAsync(ApplicationHarness.TenantA);

        OpenEhrResult<ContributionView> contribution = await _app.GetContribution.HandleAsync(
            new GetContributionQuery(ApplicationHarness.TenantA, ehr.EhrId, ehr.EhrStatus.ContributionUid),
            CancellationToken.None);

        contribution.Value.Versions.ShouldHaveSingleItem().Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
        contribution.Value.Versions[0].Kind.ShouldBe(VersionedObjectKind.EhrStatus);
        contribution.Value.Audit.ChangeType!.DefiningCode!.CodeString.ShouldBe("249");
    }
}