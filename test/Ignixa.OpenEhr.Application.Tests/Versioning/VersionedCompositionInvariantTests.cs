// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// The VERSIONED_COMPOSITION invariants (RM 1.1.0): every version of a composition keeps the archetype_node_id and the
/// persistence (category 431|persistent| or not) of the first. The server compares an update with its latest version
/// with content (for a restore of a deleted composition, the newest version the deletion deleted), and one that breaks either is
/// <see cref="OpenEhrProblem.Unprocessable"/> with a fixed text, nothing committed.
/// </summary>
public sealed class VersionedCompositionInvariantTests
{
    private const string ArchetypeChanged =
        "The composition's archetype differs from that of its latest version with content: an update keeps the archetype.";

    private const string PersistenceChanged =
        "The composition's category differs in persistence from that of its latest version with content: an update keeps a composition persistent, or keeps it not persistent.";

    private const string OtherArchetypeId = "openEHR-EHR-COMPOSITION.other.v1";
    private const string OtherArchetypeTemplateId = "ignixa_other.en.v1";

    // The test archetype with its concept spelled in another case: another archetype, compared ordinally.
    private const string OtherCaseArchetypeId = "openEHR-EHR-COMPOSITION.Test.v1";
    private const string OtherCaseTemplateId = "ignixa_case.en.v1";

    // The test archetype under another template that permits both composition categories.
    private const string AnyCategoryTemplateId = "ignixa_any_category.en.v1";

    // The test archetype under another template (the test template's constraints, another id).
    private const string SameArchetypeTemplateId = "ignixa_same_archetype.en.v1";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;

    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenAComposition_WhenUpdatedWithAnotherArchetype_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, Of(OtherArchetypeTemplateId, OtherArchetypeId));

        ShouldBeUnprocessable(result, ArchetypeChanged);
        await ShouldBeLatestAsync(ehr, first.Uid);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenAComposition_WhenUpdatedWithItsArchetypeSpelledInAnotherCase_ThenUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherCaseTemplateId, OtherCaseArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, Of(OtherCaseTemplateId, OtherCaseArchetypeId));

        ShouldBeUnprocessable(result, ArchetypeChanged);
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    [Fact]
    public async Task GivenAComposition_WhenUpdatedWithTheSameArchetypeUnderAnotherTemplate_ThenTheUpdateIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(OptText.TestTemplate(SameArchetypeTemplateId, string.Empty));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, OpenEhrTestRm.Composition("Other template", SameArchetypeTemplateId));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Problem.ToString());
        result.Value.Uid.TrunkVersion.ShouldBe(2);
        result.Value.Data.ShouldBeOfType<Composition>().ArchetypeDetails!.TemplateId!.Value.ShouldBe(SameArchetypeTemplateId);
    }

    [Theory]
    [InlineData("433", "event", "431", "persistent")]
    [InlineData("431", "persistent", "433", "event")]
    public async Task GivenAComposition_WhenUpdatedWithACategoryOfTheOtherPersistence_ThenUnprocessableAndNothingIsCommitted(
        string firstCode, string firstRubric, string nextCode, string nextRubric)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(AnyCategory());
        VersionView first = await CreateAsync(ehr, Categorised(firstCode, firstRubric));

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, Categorised(nextCode, nextRubric));

        ShouldBeUnprocessable(result, PersistenceChanged);
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    [Theory]
    [InlineData("433", "event")]
    [InlineData("431", "persistent")]
    public async Task GivenAComposition_WhenUpdatedWithACategoryOfTheSamePersistence_ThenTheUpdateIsCommitted(string code, string rubric)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(AnyCategory());
        VersionView first = await CreateAsync(ehr, Categorised(code, rubric));

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, Categorised(code, rubric));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Problem.ToString());
        result.Value.Uid.TrunkVersion.ShouldBe(2);
    }

    [Fact]
    public async Task GivenAnUpdateChangingBothTheArchetypeAndThePersistence_WhenCommitted_ThenBothRefusalsAreListed()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        string optXml = OptText.ReplaceFirst(
            RootedAt(OtherArchetypeTemplateId, OtherArchetypeId), "<code_list>433</code_list>", "<code_list>431</code_list>");
        await ProvisionAsync(optXml);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Composition next = Of(OtherArchetypeTemplateId, OtherArchetypeId);
        next.Category = ApplicationHarness.OpenEhrCoded("431", "persistent");

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, next);

        ShouldBeUnprocessable(result, ArchetypeChanged, PersistenceChanged);
    }

    [Fact]
    public async Task GivenACompositionWithoutACategory_WhenUpdated_ThenTheRmRuleRefusesItBeforeThePersistenceIsCompared()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Composition next = OpenEhrTestRm.Composition();
        next.Category = null;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, next);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.ShouldNotBeEmpty();
        errors.ShouldAllBe(error => error.StartsWith("/category", StringComparison.Ordinal));
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    [Fact]
    public async Task GivenACompositionWithACategoryOfAnotherTerminology_WhenUpdated_ThenTheTemplateRefusesItBeforeThePersistenceIsCompared()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Composition next = OpenEhrTestRm.Composition();
        next.Category = new DvCodedText
        {
            Value = "persistent",
            DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "local" }, CodeString = "431" },
        };

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, next);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.ShouldNotBeEmpty();
        errors.ShouldAllBe(error => error.StartsWith("/category", StringComparison.Ordinal));
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    [Fact]
    public async Task GivenAnObjectWhoseLatestVersionDriftedFromTheFirstsArchetype_WhenUpdatedWithTheLatestsArchetype_ThenTheUpdateIsCommitted()
    {
        (EhrView ehr, ObjectVersionId drifted) = await DriftedAsync();

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, drifted, Of(OtherArchetypeTemplateId, OtherArchetypeId));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Problem.ToString());
        result.Value.Uid.TrunkVersion.ShouldBe(3);
    }

    [Fact]
    public async Task GivenAnObjectWhoseLatestVersionDriftedFromTheFirstsArchetype_WhenUpdatedWithTheFirstsArchetype_ThenUnprocessable()
    {
        (EhrView ehr, ObjectVersionId drifted) = await DriftedAsync();

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, drifted, OpenEhrTestRm.Composition());

        ShouldBeUnprocessable(result, ArchetypeChanged);
        await ShouldBeLatestAsync(ehr, drifted);
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenRestoredWithAnotherArchetype_ThenUnprocessableAndItStaysDeleted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, deleted.Uid, Of(OtherArchetypeTemplateId, OtherArchetypeId));

        ShouldBeUnprocessable(result, ArchetypeChanged);
        await ShouldBeLatestAsync(ehr, deleted.Uid);
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenRestoredWithItsArchetype_ThenTheRestoreIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, deleted.Uid, OpenEhrTestRm.Composition("Restored"));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Problem.ToString());
        result.Value.Uid.TrunkVersion.ShouldBe(3);
        result.Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenTheStoreHasNoVersionUnderTheDeletionsPrecedingUid_ThenTheRestoreIsStillComparedWithTheNewestVersionWithContent()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, first.Uid);
        UpdateCompositionHandler handler = HandlerWithoutVersionByUid();

        OpenEhrResult<VersionView> refused = await RestoreAsync(handler, ehr, deleted.Uid, Of(OtherArchetypeTemplateId, OtherArchetypeId));
        OpenEhrResult<VersionView> restored = await RestoreAsync(handler, ehr, deleted.Uid, OpenEhrTestRm.Composition("Restored"));

        ShouldBeUnprocessable(refused, ArchetypeChanged);
        restored.IsSuccess.ShouldBeTrue(restored.IsSuccess ? null : restored.Problem.ToString());
        restored.Value.Uid.TrunkVersion.ShouldBe(3);
    }

    [Fact]
    public async Task GivenADeletedObjectWhoseVersionsDrifted_WhenTheDeletionsPredecessorCannotBeReadByUid_ThenTheRestoreIsComparedWithTheNewestVersionWithContentNotTheOldest()
    {
        // v1 of the test archetype, v2 of the other archetype (stored before the rule), v3 the deletion of v2.
        (EhrView ehr, ObjectVersionId drifted) = await DriftedAsync();
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, drifted);
        UpdateCompositionHandler handler = HandlerWithoutVersionByUid();

        OpenEhrResult<VersionView> backToOldest = await RestoreAsync(handler, ehr, deleted.Uid, OpenEhrTestRm.Composition("Back to the first"));
        OpenEhrResult<VersionView> keepingNewest =
            await RestoreAsync(handler, ehr, deleted.Uid, Of(OtherArchetypeTemplateId, OtherArchetypeId));

        ShouldBeUnprocessable(backToOldest, ArchetypeChanged);
        keepingNewest.IsSuccess.ShouldBeTrue(keepingNewest.IsSuccess ? null : keepingNewest.Problem.ToString());
        keepingNewest.Value.Uid.TrunkVersion.ShouldBe(4);
        keepingNewest.Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAStaleUpdateThatAlsoChangesTheArchetype_WhenCommitted_ThenItIsAVersionConflictNotTheArchetypeRefusal()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView latest = (await UpdateAsync(ehr, first.Uid, OpenEhrTestRm.Composition("Newer"))).Value;

        OpenEhrResult<VersionView> result = await UpdateAsync(ehr, first.Uid, Of(OtherArchetypeTemplateId, OtherArchetypeId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(latest.Uid.Value);
        await ShouldBeLatestAsync(ehr, latest.Uid);
    }

    [Fact]
    public async Task GivenAStaleContributionVersionThatAlsoChangesTheArchetype_WhenCommitted_ThenItIsAVersionConflictNotTheArchetypeRefusal()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView latest = (await UpdateAsync(ehr, first.Uid, OpenEhrTestRm.Composition("Newer"))).Value;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(Of(OtherArchetypeTemplateId, OtherArchetypeId), first.Uid, ApplicationHarness.ChangeType("251"))],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(latest.Uid.Value);
        await ShouldBeLatestAsync(ehr, latest.Uid);
    }

    [Fact]
    public async Task GivenAContributionWhoseSecondVersionChangesTheArchetype_WhenCommitted_ThenUnprocessableLabelledWithThatVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(OpenEhrTestRm.Composition("Valid sibling"), null, ApplicationHarness.ChangeType("249")),
                    new ContributionVersionInput(Of(OtherArchetypeTemplateId, OtherArchetypeId), first.Uid, ApplicationHarness.ChangeType("251")),
                ],
                AuditInput.Empty),
            CancellationToken.None);

        ShouldBeUnprocessable(result, $"versions[1]: {ArchetypeChanged}");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    [Fact]
    public async Task GivenAContributionWithTwoVersionsOfOneComposition_WhenCommitted_ThenTheSecondIsStillARequestErrorSoNoVersionIsComparedWithAnother()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId second = ObjectVersionId.Create(first.Uid.ObjectIdPart, first.Uid.CreatingSystemId, 2);

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(OpenEhrTestRm.Composition("Second"), first.Uid, ApplicationHarness.ChangeType("251")),
                    new ContributionVersionInput(Of(OtherArchetypeTemplateId, OtherArchetypeId), second, ApplicationHarness.ChangeType("251")),
                ],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["versions[1]: its versioned object is already changed by versions[0]; a contribution holds one version per object."]);
        await ShouldBeLatestAsync(ehr, first.Uid);
    }

    private static void ShouldBeUnprocessable<T>(OpenEhrResult<T> result, params string[] errors)
        where T : notnull
    {
        result.IsSuccess.ShouldBeFalse("the update was committed");
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(errors);
    }

    // The test template's root archetype replaced by archetypeId, under templateId.
    private static string RootedAt(string templateId, string archetypeId) =>
        OptText.ReplaceFirst(
            OptText.TestTemplate(templateId, string.Empty),
            $"<value>{OpenEhrTestRm.CompositionArchetypeId}</value>",
            $"<value>{archetypeId}</value>");

    private static string AnyCategory() =>
        OptText.ReplaceFirst(
            OptText.TestTemplate(AnyCategoryTemplateId, string.Empty),
            "<code_list>433</code_list>",
            "<code_list>433</code_list><code_list>431</code_list>");

    // A test COMPOSITION of the template templateId, whose root archetype is archetypeId.
    private static Composition Of(string templateId, string archetypeId)
    {
        Composition composition = OpenEhrTestRm.Composition("Other archetype", templateId);
        composition.ArchetypeNodeId = archetypeId;
        composition.ArchetypeDetails!.ArchetypeId = new ArchetypeId { Value = archetypeId };
        return composition;
    }

    private static Composition Categorised(string code, string rubric)
    {
        Composition composition = OpenEhrTestRm.Composition("Categorised", AnyCategoryTemplateId);
        composition.Category = ApplicationHarness.OpenEhrCoded(code, rubric);
        return composition;
    }

    private async Task ProvisionAsync(string optXml)
    {
        OpenEhrResult<TemplateView> uploaded = await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, optXml), CancellationToken.None);
        uploaded.IsSuccess.ShouldBeTrue(uploaded.IsSuccess ? null : uploaded.Problem.ToString());
    }

    // An object whose version 1 is of the test archetype and whose version 2, written by the store alone (as data stored
    // before the rule), is of the other archetype.
    private async Task<(EhrView Ehr, ObjectVersionId Drifted)> DriftedAsync()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(RootedAt(OtherArchetypeTemplateId, OtherArchetypeId));
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        ObjectVersionId drifted = await SeededCompositionVersions.AppendAsync(
            _app.Store,
            Tenant,
            ehr.EhrId,
            Guid.Parse(first.Uid.ObjectIdPart),
            composition =>
            {
                composition.ArchetypeNodeId = OtherArchetypeId;
                composition.ArchetypeDetails!.ArchetypeId = new ArchetypeId { Value = OtherArchetypeId };
                composition.ArchetypeDetails.TemplateId = new TemplateId { Value = OtherArchetypeTemplateId };
            });
        return (ehr, drifted);
    }

    // The update handler over the store that finds no version by its exact uid (see NoVersionByUid).
    private UpdateCompositionHandler HandlerWithoutVersionByUid() =>
        new(
            _app.Store,
            new NoVersionByUid(_app.Store),
            _app.UnitOfWork,
            _app.SystemIds,
            _app.Options,
            _app.Time,
            _app.Templates,
            _app.CodeMemberships);

    private Task<OpenEhrResult<VersionView>> RestoreAsync(
        UpdateCompositionHandler handler, EhrView ehr, ObjectVersionId deleted, Composition composition) =>
        handler.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(deleted.ObjectIdPart), deleted, composition, AuditInput.Empty),
            CancellationToken.None);

    private async Task<VersionView> CreateAsync(EhrView ehr, Composition composition)
    {
        OpenEhrResult<VersionView> created = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);
        created.IsSuccess.ShouldBeTrue(created.IsSuccess ? null : created.Problem.ToString());
        return created.Value;
    }

    private Task<OpenEhrResult<VersionView>> UpdateAsync(EhrView ehr, ObjectVersionId preceding, Composition composition) =>
        _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(preceding.ObjectIdPart), preceding, composition, AuditInput.Empty),
            CancellationToken.None);

    private async Task ShouldBeLatestAsync(EhrView ehr, ObjectVersionId expected)
    {
        VersionRecord latest = (await _app.Store.GetLatestVersionAsync(Tenant, ehr.EhrId, Guid.Parse(expected.ObjectIdPart), CancellationToken.None))
            .ShouldNotBeNull();
        latest.Uid.Value.ShouldBe(expected.Value);
    }

    // The store, except that no version is found by its exact uid: as when a deletion's preceding uid is not spelled as the
    // stored one, so only the version listing reaches the version the deletion deleted.
    private sealed class NoVersionByUid(IVersionedObjectStore inner) : IVersionedObjectStore
    {
        public Task<VersionedObjectRecord?> GetVersionedObjectAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
            inner.GetVersionedObjectAsync(tenantId, ehrId, uid, cancellationToken);

        public Task<VersionRecord?> GetLatestVersionAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
            inner.GetLatestVersionAsync(tenantId, ehrId, uid, cancellationToken);

        public Task<VersionRecord?> GetVersionAsync(TenantId tenantId, Guid ehrId, ObjectVersionId versionUid, CancellationToken cancellationToken) =>
            Task.FromResult<VersionRecord?>(null);

        public Task<VersionRecord?> GetVersionAtTimeAsync(TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken) =>
            inner.GetVersionAtTimeAsync(tenantId, ehrId, uid, time, cancellationToken);

        public Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
            inner.GetVersionsAsync(tenantId, ehrId, uid, cancellationToken);
    }
}
