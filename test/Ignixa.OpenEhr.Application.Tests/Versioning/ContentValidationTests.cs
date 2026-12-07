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
/// Content missing RM-mandatory attributes, and a missing contribution version, are invalid input: they are reported
/// with their paths and never reach the unit of work.
/// </summary>
public sealed class ContentValidationTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenCompositionMissingMandatoryAttributes_WhenCreatingIt_ThenInvalidListsThePathsAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Composer = null;
        composition.Category = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.Count.ShouldBe(2);
        errors.ShouldContain(e => e.StartsWith("/category: ", StringComparison.Ordinal));
        errors.ShouldContain(e => e.StartsWith("/composer: ", StringComparison.Ordinal));
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionMissingANestedMandatoryAttribute_WhenUpdatingIt_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Language!.TerminologyId = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, composition, AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("/language/terminology_id: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusWhoseSubjectReferenceHasNoType_WhenUpdatingIt_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "p-1"));
        status.Subject!.ExternalRef!.Type = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("/subject/external_ref/type: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusWithoutSubject_WhenCreatingEhr_ThenTheDefaultedSubjectSatisfiesValidation()
    {
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Subject = null;

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(Tenant, status, AuditInput.Empty), CancellationToken.None);

        result.Value.EhrStatus.Data.ShouldBeOfType<EhrStatus>().Subject.ShouldBeOfType<PartySelf>();
    }

    [Fact]
    public async Task GivenCompositionWithAnIncompleteUid_WhenCreatingIt_ThenTheServerUidReplacesItAndItIsAccepted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Uid = new HierObjectId();

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        result.Value.Data.ShouldBeOfType<Composition>().Uid!.Value.ShouldBe(result.Value.Uid.Value);
    }

    [Fact]
    public async Task GivenContributionVersionMissingMandatoryAttributes_WhenCommitting_ThenInvalidForThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Territory = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(composition, null, ApplicationHarness.ChangeType("249")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[1]: /territory: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithANullContentItem_WhenCreatingIt_ThenInvalidAtTheItemPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content!.Add(null!);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("/content[0]: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithANullContentItem_WhenUpdatingIt_ThenInvalidAtTheItemPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content!.Add(null!);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, composition, AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("/content[0]: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionVersionWithANullContentItem_WhenCommitting_ThenInvalidAtTheItemPathOfThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content!.Add(null!);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(composition, null, ApplicationHarness.ChangeType("249")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[1]: /content[0]: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithTextThatHasNoJsonForm_WhenCreatingIt_ThenInvalidAtItsJsonPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();

        // An unpaired surrogate satisfies every RM rule, but no JSON text can hold it.
        composition.Name = new DvText { Value = "\uD800" };
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldBe("$.name.value: The string is not valid Unicode (an unpaired surrogate)");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenNullContributionVersion_WhenCommitting_ThenInvalidForThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            null!);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[1]: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        _app.CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);
}
