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
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// A supplied committer and description are RM-validated (mandatory attributes and RM invariants) and copied like
/// content: an incomplete or invalid one, or one with no canonical JSON form, is invalid input reported by field, path
/// and rule (never by value) and never reaches the unit of work, for a version's audit and a contribution's own audit
/// alike; the caller's objects are neither changed nor kept.
/// </summary>
public sealed class AuditValidationTests
{
    private const string Unrepresentable = "\uD800";
    private const string CanonicalJsonError = "the value cannot be represented in canonical JSON.";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenDescriptionWithoutAValue_WhenCreatingAComposition_ThenInvalidAtItsPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, new AuditInput(Description: new DvText()));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldStartWith("description/value: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCommitterWithAnIncompleteExternalRef_WhenCreatingAComposition_ThenInvalidAtItsPathWithoutTheValues()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, new AuditInput(Committer: IncompleteCommitter()));

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldStartWith("committer/external_ref/id: ");
        error.ShouldNotContain("Dr Zq7");
        error.ShouldNotContain("zq7.ns");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenDescriptionWithNoJsonForm_WhenUpdatingAComposition_ThenInvalidAtItsPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant,
                ehr.EhrId,
                Guid.Parse(first.Uid.ObjectIdPart),
                first.Uid,
                OpenEhrTestRm.Composition(),
                new AuditInput(Description: new DvText { Value = Unrepresentable })),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldBe("description/value: " + CanonicalJsonError);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCommitterWithNoJsonForm_WhenDeletingAComposition_ThenInvalidAndItIsNotDeleted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(
                Tenant, ehr.EhrId, first.Uid, new AuditInput(Committer: new PartyIdentified { Name = Unrepresentable })),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldBe("committer/name: " + CanonicalJsonError);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenInvalidVersionAndContributionAudits_WhenCommittingAContribution_ThenEveryAuditErrorIsReportedAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(
                        OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249") with { Description = new DvText() }),
                    new ContributionVersionInput(
                        OpenEhrTestRm.Composition(),
                        null,
                        ApplicationHarness.ChangeType("249") with { Description = new DvText { Value = Unrepresentable } }),
                ],
                new AuditInput(Committer: IncompleteCommitter(), Description: new DvText { Value = Unrepresentable })),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
        [
            "audit: committer/external_ref/id: Mandatory attribute 'id' of PARTY_REF is missing.",
            "audit: description/value: " + CanonicalJsonError,
            "versions[0]: description/value: Mandatory attribute 'value' of DV_TEXT is missing.",
            "versions[1]: description/value: " + CanonicalJsonError,
        ]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenDescriptionWithABlankValue_WhenCreatingAComposition_ThenInvalidByRuleAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, new AuditInput(Description: new DvText { Value = "  " }));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldBe("description/value: Attribute 'value' of DV_TEXT must not be empty or whitespace.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCommittersWhoseReferenceIdIsNotAHierObjectId_WhenCommittingAContribution_ThenEachIsInvalidByRuleWithoutTheValue()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(
                        OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249") with { Committer = MalformedReferenceCommitter() }),
                ],
                new AuditInput(Committer: MalformedReferenceCommitter())),
            CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.ShouldBe(
        [
            "audit: committer/external_ref/id/value: Attribute 'value' of HIER_OBJECT_ID is not a valid HIER_OBJECT_ID (root[::extension]).",
            "versions[0]: committer/external_ref/id/value: Attribute 'value' of HIER_OBJECT_ID is not a valid HIER_OBJECT_ID (root[::extension]).",
        ]);
        errors.ShouldAllBe(error => !error.Contains("Zq7", StringComparison.Ordinal));
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenValidCommitterAndDescription_WhenCommitting_ThenTheCommittedAuditHoldsCopiesAndTheCallersObjectsAreUnchanged()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var committer = new PartyIdentified { Name = "Dr Committer" };
        var description = new DvText { Value = "Reviewed" };
        string committerJson = OpenEhrJson.Serialize(committer);
        string descriptionJson = OpenEhrJson.Serialize(description);

        VersionView created = (await CreateCompositionAsync(ehr.EhrId, new AuditInput(committer, description))).Value;
        ContributionView contribution = (await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(OpenEhrTestRm.Composition(), null, new AuditInput(committer, description, ApplicationHarness.OpenEhrCoded("249", "creation")))],
                new AuditInput(committer, description)),
            CancellationToken.None)).Value;

        created.CommitAudit.Committer.ShouldNotBeSameAs(committer);
        created.CommitAudit.Description.ShouldNotBeSameAs(description);
        OpenEhrJson.Serialize(created.CommitAudit.Committer!).ShouldBe(committerJson);
        OpenEhrJson.Serialize(created.CommitAudit.Description!).ShouldBe(descriptionJson);
        OpenEhrJson.Serialize(contribution.Audit.Committer!).ShouldBe(committerJson);
        OpenEhrJson.Serialize(committer).ShouldBe(committerJson);
        OpenEhrJson.Serialize(description).ShouldBe(descriptionJson);
    }

    private static PartyIdentified IncompleteCommitter() =>
        new()
        {
            Name = "Dr Zq7",
            ExternalRef = new PartyRef { Namespace = "zq7.ns", Type = "PERSON" },
        };

    private static PartyIdentified MalformedReferenceCommitter() =>
        new()
        {
            Name = "Dr Committer",
            ExternalRef = new PartyRef { Namespace = "staff", Type = "PERSON", Id = new HierObjectId { Value = "Zq7 not a uid" } },
        };

    private Task<OpenEhrResult<VersionView>> CreateCompositionAsync(Guid ehrId, AuditInput audit) =>
        _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehrId, OpenEhrTestRm.Composition(), audit), CancellationToken.None);
}
