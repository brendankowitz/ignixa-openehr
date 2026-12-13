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

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Tenant A owns an EHR (with a subject), a composition with two versions and their contributions. Tenant B uses the
/// same ids: first without an EHR of its own, then with its own EHR under the same EHR id.
/// </summary>
public sealed class TenantIsolationTests
{
    private static readonly TenantId TenantA = ApplicationHarness.TenantA;
    private static readonly TenantId TenantB = ApplicationHarness.TenantB;
    private static readonly Guid EhrId = Guid.Parse("5c4e1b8a-9f0d-4e2b-a1c3-7d6e5f4a3b2c");
    private static readonly SubjectKey Subject = new("patients", "p-1");
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenTenantAData_WhenTenantBQueriesWithTheSameIds_ThenEveryQueryIsEhrNotFound()
    {
        Seed seed = await SeedTenantAAsync();
        Guid compositionUid = Guid.Parse(seed.Composition.Uid.ObjectIdPart);

        (await _app.GetEhr.HandleAsync(new GetEhrQuery(TenantB, EhrId), default)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.GetEhrBySubject.HandleAsync(new GetEhrBySubjectQuery(TenantB, Subject), default)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(TenantB, EhrId, seed.Ehr.EhrStatus.Uid, null), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(TenantB, EhrId, seed.Composition.Uid.Value!, null), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.GetVersionedObject.HandleAsync(new GetVersionedObjectQuery(TenantB, EhrId, VersionedObjectKind.Composition, compositionUid), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.GetRevisionHistory.HandleAsync(new GetRevisionHistoryQuery(TenantB, EhrId, VersionedObjectKind.Composition, compositionUid), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.GetVersion.HandleAsync(new GetVersionQuery(TenantB, EhrId, VersionedObjectKind.Composition, compositionUid, null, null), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.GetContribution.HandleAsync(new GetContributionQuery(TenantB, EhrId, seed.Composition.ContributionUid), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
    }

    [Fact]
    public async Task GivenBothTenantsHaveTheEhrId_WhenTenantBQueriesTenantAObjects_ThenEveryQueryIsNotFound()
    {
        Seed seed = await SeedTenantAAsync();
        EhrView ehrB = (await _app.CreateEhrWithId.HandleAsync(new CreateEhrWithIdCommand(TenantB, EhrId, null, AuditInput.Empty), default)).Value;
        Guid compositionUid = Guid.Parse(seed.Composition.Uid.ObjectIdPart);
        Guid statusUidA = Guid.Parse(seed.Ehr.EhrStatus.Uid.ObjectIdPart);

        (await _app.GetEhr.HandleAsync(new GetEhrQuery(TenantB, EhrId), default)).Value.EhrStatus.Uid.Value.ShouldBe(ehrB.EhrStatus.Uid.Value);
        (await _app.GetEhrBySubject.HandleAsync(new GetEhrBySubjectQuery(TenantB, Subject), default)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(TenantB, EhrId, seed.Ehr.EhrStatus.Uid, null), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(TenantB, EhrId, seed.Composition.Uid.Value!, null), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(TenantB, EhrId, seed.Composition.Uid.ObjectIdPart, null), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetVersionedObject.HandleAsync(new GetVersionedObjectQuery(TenantB, EhrId, VersionedObjectKind.Composition, compositionUid), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetVersionedObject.HandleAsync(new GetVersionedObjectQuery(TenantB, EhrId, VersionedObjectKind.EhrStatus, statusUidA), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetRevisionHistory.HandleAsync(new GetRevisionHistoryQuery(TenantB, EhrId, VersionedObjectKind.Composition, compositionUid), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetVersion.HandleAsync(new GetVersionQuery(TenantB, EhrId, VersionedObjectKind.Composition, compositionUid, seed.Composition.Uid, null), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.GetContribution.HandleAsync(new GetContributionQuery(TenantB, EhrId, seed.Composition.ContributionUid), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    [Fact]
    public async Task GivenTenantAData_WhenTenantBWritesWithTheSameIds_ThenEveryWriteFailsAndTenantAIsUnchanged()
    {
        Seed seed = await SeedTenantAAsync();
        Guid compositionUid = Guid.Parse(seed.Composition.Uid.ObjectIdPart);

        (await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(TenantB, EhrId, seed.Ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(), AuditInput.Empty), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.CreateComposition.HandleAsync(new CreateCompositionCommand(TenantB, EhrId, OpenEhrTestRm.Composition(), AuditInput.Empty), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(TenantB, EhrId, compositionUid, seed.Composition.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.DeleteComposition.HandleAsync(new DeleteCompositionCommand(TenantB, EhrId, seed.Composition.Uid, AuditInput.Empty), default))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));
        (await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                TenantB, EhrId, [new ContributionVersionInput(null, seed.Composition.Uid, ApplicationHarness.ChangeType("523"))], AuditInput.Empty),
            default)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(EhrId));

        await ShouldBeUnchangedAsync(seed);
    }

    [Fact]
    public async Task GivenBothTenantsHaveTheEhrId_WhenTenantBWritesTenantAObjects_ThenEveryWriteFailsAndTenantAIsUnchanged()
    {
        Seed seed = await SeedTenantAAsync();
        (await _app.CreateEhrWithId.HandleAsync(new CreateEhrWithIdCommand(TenantB, EhrId, null, AuditInput.Empty), default)).IsSuccess.ShouldBeTrue();
        Guid compositionUid = Guid.Parse(seed.Composition.Uid.ObjectIdPart);

        (await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(TenantB, EhrId, seed.Ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(), AuditInput.Empty), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>();
        (await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(TenantB, EhrId, compositionUid, seed.Composition.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.DeleteComposition.HandleAsync(new DeleteCompositionCommand(TenantB, EhrId, seed.Composition.Uid, AuditInput.Empty), default))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                TenantB, EhrId, [new ContributionVersionInput(null, seed.Composition.Uid, ApplicationHarness.ChangeType("523"))], AuditInput.Empty),
            default)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await _app.CreateEhr.HandleAsync(new CreateEhrCommand(TenantB, OpenEhrTestRm.EhrStatus(Subject), AuditInput.Empty), default))
            .IsSuccess.ShouldBeTrue();

        await ShouldBeUnchangedAsync(seed);
    }

    private async Task<Seed> SeedTenantAAsync()
    {
        EhrView ehr = (await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(TenantA, EhrId, OpenEhrTestRm.EhrStatus(Subject), AuditInput.Empty), default)).Value;
        VersionView first = await _app.CreateCompositionAsync(TenantA, EhrId);
        VersionView second = await _app.UpdateCompositionAsync(TenantA, EhrId, first.Uid);
        return new Seed(ehr, second);
    }

    private async Task ShouldBeUnchangedAsync(Seed seed)
    {
        (await _app.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(TenantA, EhrId, null, null), default))
            .Value.Uid.Value.ShouldBe(seed.Ehr.EhrStatus.Uid.Value);
        VersionView composition = (await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(TenantA, EhrId, seed.Composition.Uid.ObjectIdPart, null), default)).Value;
        composition.Uid.Value.ShouldBe(seed.Composition.Uid.Value);
        composition.IsDeleted.ShouldBeFalse();
        (await _app.GetEhrBySubject.HandleAsync(new GetEhrBySubjectQuery(TenantA, Subject), default)).Value.EhrId.ShouldBe(EhrId);
    }

    private sealed record Seed(EhrView Ehr, VersionView Composition);
}