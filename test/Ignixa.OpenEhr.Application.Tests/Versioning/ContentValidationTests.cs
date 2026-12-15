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
/// Content that breaks an RM rule (a missing mandatory attribute or a violated RM invariant) or has no canonical JSON
/// form is unprocessable (422); a missing contribution version is invalid input (400). Either way the errors are
/// reported with their paths and rules, never their values, and never reach the unit of work.
/// </summary>
public sealed class ContentValidationTests
{
    private const string CanonicalJsonError = "the content cannot be represented in canonical JSON.";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenCompositionMissingMandatoryAttributes_WhenCreatingIt_ThenUnprocessableListsThePathsAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Composer = null;
        composition.Category = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.Count.ShouldBe(2);
        errors.ShouldContain(e => e.StartsWith("/category: ", StringComparison.Ordinal));
        errors.ShouldContain(e => e.StartsWith("/composer: ", StringComparison.Ordinal));
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionMissingANestedMandatoryAttribute_WhenUpdatingIt_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Language!.TerminologyId = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, composition, AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("/language/terminology_id: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusWhoseSubjectReferenceHasNoType_WhenUpdatingIt_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus(new SubjectKey("patients", "p-1"));
        status.Subject!.ExternalRef!.Type = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("/subject/external_ref/type: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionEhrStatusVersionWithoutSubject_WhenCommitting_ThenInvalidForThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Subject = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(status, ehr.EhrStatus.Uid, ApplicationHarness.ChangeType("251")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["versions[1]: EHR_STATUS.subject is mandatory."]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionEhrStatusVersionWithoutSubjectWithAWrongUidAndAMissingName_WhenCommitting_ThenOnlyTheUidAndSubjectErrorsAreReportedAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView otherObject = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.Subject = null;
        status.Uid = ObjectVersionId.Parse(otherObject.Uid.Value!);
        status.Name = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(status, ehr.EhrStatus.Uid, ApplicationHarness.ChangeType("251")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
        [
            "versions[1]: EHR_STATUS.uid does not name the versioned object being updated.",
            "versions[1]: EHR_STATUS.subject is mandatory.",
        ]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _app.GetEhrStatus.HandleAsync(
            new GetEhrStatusQuery(Tenant, ehr.EhrId, null, null), CancellationToken.None)).Value.Uid.TrunkVersion.ShouldBe(1);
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

    [Theory]
    [InlineData(false, "/composer: ")]
    [InlineData(true, "versions[0]: /composer: ")]
    public async Task GivenUnrepresentableRootUidAndMissingComposer_WhenCreatingComposition_ThenOnlyTheMissingComposerIsReported(
        bool viaContribution, string expectedPath)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        var uid = new HierObjectId { Value = "\uD800" };
        composition.Uid = uid;
        composition.Composer = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrProblem problem = await CreateProblemAsync(ehr.EhrId, composition, viaContribution);

        problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem()
            .ShouldBe(expectedPath + "Mandatory attribute 'composer' of COMPOSITION is missing.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        composition.Uid.ShouldBeSameAs(uid);
        uid.Value.ShouldBe("\uD800");
        composition.Composer.ShouldBeNull();
    }

    [Theory]
    [InlineData(false, "/composer/external_ref/id/value: ")]
    [InlineData(true, "versions[0]: /composer/external_ref/id/value: ")]
    public async Task GivenCompositionWhoseIncompleteUidIsAlsoTheComposerReferenceId_WhenCreatingIt_ThenUnprocessableAtTheReferencePathAndNothingIsCommitted(
        bool viaContribution, string expectedPath)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();

        var incomplete = new HierObjectId();
        composition.Uid = incomplete;
        composition.Composer = new PartyIdentified
        {
            Name = "Test composer",
            ExternalRef = new PartyRef { Namespace = "staff", Type = "PERSON", Id = incomplete },
        };
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrProblem problem = await CreateProblemAsync(ehr.EhrId, composition, viaContribution);

        problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith(expectedPath);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        composition.Uid.ShouldBeSameAs(incomplete);
        composition.Composer.ExternalRef!.Id.ShouldBeSameAs(incomplete);
        incomplete.Value.ShouldBeNull();
    }

    [Fact]
    public async Task GivenContributionVersionMissingMandatoryAttributes_WhenCommitting_ThenUnprocessableForThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Territory = null;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(composition, null, ApplicationHarness.ChangeType("249")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[1]: /territory: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithANullContentItem_WhenCreatingIt_ThenUnprocessableAtTheItemPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content!.Add(null!);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("/content[0]: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithANullContentItem_WhenUpdatingIt_ThenUnprocessableAtTheItemPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content!.Add(null!);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, composition, AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("/content[0]: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionVersionWithANullContentItem_WhenCommitting_ThenUnprocessableAtTheItemPathOfThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content!.Add(null!);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249")),
            new ContributionVersionInput(composition, null, ApplicationHarness.ChangeType("249")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldStartWith("versions[1]: /content[0]: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithTextThatHasNoJsonForm_WhenCreatingIt_ThenUnprocessableAtItsJsonPathAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();

        // An unpaired surrogate satisfies every RM rule, but no JSON text can hold it.
        composition.Name = new DvText { Value = "\uD800" };
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem()
            .ShouldBe("/name/value: " + CanonicalJsonError);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusWithAValueTheSerializerCannotWrite_WhenUpdatingIt_ThenUnprocessableAtItsJsonPathWithoutTheValue()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus();

        // 2^53 + 1 satisfies every RM rule, but a Real cannot hold it exactly; the serializer's reason quotes it.
        const long Inexact = 9_007_199_254_740_993;
        status.OtherDetails = new ItemTree
        {
            Name = new DvText { Value = "details" },
            ArchetypeNodeId = "at0001",
            Items =
            [
                new Element
                {
                    Name = new DvText { Value = "measure" },
                    ArchetypeNodeId = "at0002",
                    Value = new DvQuantity { Magnitude = 1, Units = "kg", Accuracy = Inexact },
                },
            ],
        };
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem();
        error.ShouldBe("/other_details/items[0]/value/accuracy: " + CanonicalJsonError);
        error.ShouldNotContain(Inexact.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // The RM invariants, not only the mandatory attributes: an identifier outside its BASE lexical form is reported by path
    // and rule, and the message never quotes the submitted value.
    [Theory]
    [InlineData(false, "/composer/external_ref/id/value: ")]
    [InlineData(true, "versions[0]: /composer/external_ref/id/value: ")]
    public async Task GivenCompositionWhoseComposerReferenceIdIsNotAHierObjectId_WhenCreatingIt_ThenUnprocessableByRuleWithoutTheValueAndNothingIsCommitted(
        bool viaContribution, string expectedPath)
    {
        const string Malformed = "Zq7 not a uid";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Composer = new PartyIdentified
        {
            Name = "Test composer",
            ExternalRef = new PartyRef { Namespace = "staff", Type = "PERSON", Id = new HierObjectId { Value = Malformed } },
        };
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrProblem problem = await CreateProblemAsync(ehr.EhrId, composition, viaContribution);

        string error = problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem();
        error.ShouldBe(expectedPath + "Attribute 'value' of HIER_OBJECT_ID is not a valid HIER_OBJECT_ID (root[::extension]).");
        error.ShouldNotContain("Zq7");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // Blank or empty, the archetype node id breaks one RM rule, reported once (by the RM validator, not again by the
    // EHR_STATUS rules).
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GivenEhrStatusWithABlankArchetypeNodeId_WhenUpdatingIt_ThenOneUnprocessableAtItsPathAndNothingIsCommitted(string archetypeNodeId)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.ArchetypeNodeId = archetypeNodeId;
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem()
            .ShouldBe("/archetype_node_id: Attribute 'archetype_node_id' of EHR_STATUS must not be empty or whitespace.");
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

    private async Task<OpenEhrProblem> CreateProblemAsync(Guid ehrId, Composition composition, bool viaContribution) =>
        viaContribution
            ? (await CommitAsync(ehrId, new ContributionVersionInput(composition, null, ApplicationHarness.ChangeType("249")))).Problem
            : (await _app.CreateComposition.HandleAsync(
                new CreateCompositionCommand(Tenant, ehrId, composition, AuditInput.Empty), CancellationToken.None)).Problem;

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        _app.CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);
}
