// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Compositions;
using Ignixa.OpenEhr.Application.Tests.EhrDirectory;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Contributions;

/// <summary>
/// <see cref="CommitSdtContributionCommand"/>: a contribution whose composition versions carry FLAT or STRUCTURED data of
/// the one template and shape the request names, committed all or nothing through the canonical contribution machinery.
/// Every attempt decodes every payload with its pinned template, one payload after another within the attempt's shared
/// budget; the answer is the reference-only contribution with the reads' warnings counted by code. Errors are labelled
/// <c>versions[i]</c> and never quote the data.
/// </summary>
public sealed class CommitSdtContributionHandlerTests
{
    private const string Creation = "249";
    private const string Modification = "251";
    private const string Deletion = "523";

    // The kind mismatch of a composition deletion (what an SDT deletion always is) whose preceding version is the directory's.
    private const string DirectoryKindMismatch = "The version's content and its preceding version are of different kinds (composition, directory).";

    // The same template as other text: a new revision under which the test bodies decode to the same composition.
    private static readonly string Conforming = OptXml + "\n<!-- revised -->";

    // The template with the other composition category: a body that leaves the category to the template decodes to a
    // persistent composition (431) under it, where it decoded to an event (433) under the original.
    private static readonly string Persistent = OptText.ReplaceFirst(OptXml, "<code_list>433</code_list>", "<code_list>431</code_list>");

    private readonly FormattedCompositionFixture _fixture = new();

    private ApplicationHarness App => _fixture.App;

    [Fact]
    public async Task GivenFlatCreations_WhenCommitted_ThenEveryCompositionIsStoredAndTheAnswerIsTheReferenceOnlyContribution()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var refusingWrites = new RefusingWriteFlatFormat();

        SdtContributionView view = (await Handler(flat: refusingWrites).HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields("One"))), Create(FlatBody(FlatFields("Two")))), CancellationToken.None)).Value;

        ContributionView contribution = view.Contribution;
        contribution.EhrId.ShouldBe(ehr.EhrId);
        contribution.Versions.Select(v => (v.Kind, v.Uid.TrunkVersion)).ShouldBe([(VersionedObjectKind.Composition, 1), (VersionedObjectKind.Composition, 1)]);
        (await NameOfAsync(ehr, contribution.Versions[0].Uid)).ShouldBe("One");
        (await NameOfAsync(ehr, contribution.Versions[1].Uid)).ShouldBe("Two");
        view.Warnings.ShouldBeEmpty();
        refusingWrites.Writes.ShouldBe(0);
        ContributionView read = (await App.GetContribution.HandleAsync(
            new GetContributionQuery(Tenant, ehr.EhrId, contribution.Uid), CancellationToken.None)).Value;
        read.Versions.Select(v => (v.Uid.Value, v.Kind)).ShouldBe(contribution.Versions.Select(v => (v.Uid.Value, v.Kind)));
    }

    [Fact]
    public async Task GivenStructuredCreations_WhenCommitted_ThenEveryCompositionIsStored()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        SdtContributionView view = (await Handler().HandleAsync(
            Command(ehr, SdtShape.Structured, Create(StructuredBody("First")), Create(StructuredBody("Second"))), CancellationToken.None)).Value;

        (await NameOfAsync(ehr, view.Contribution.Versions[0].Uid)).ShouldBe("First");
        (await NameOfAsync(ehr, view.Contribution.Versions[1].Uid)).ShouldBe("Second");
    }

    [Fact]
    public async Task GivenACreationAModificationAndADeletion_WhenCommitted_ThenAllThreeAreCommittedTogether()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");
        VersionView b = await CreateAsync(ehr, "B");

        SdtContributionView view = (await Handler().HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                Create(FlatBody(FlatFields("C"))),
                new SdtContributionVersion(FlatBody(FlatFields("A2")), a.Uid, ApplicationHarness.ChangeType(Modification)),
                new SdtContributionVersion(null, b.Uid, ApplicationHarness.ChangeType(Deletion))),
            CancellationToken.None)).Value;

        IReadOnlyList<ContributionVersionRef> versions = view.Contribution.Versions;
        versions.Count.ShouldBe(3);
        (await NameOfAsync(ehr, versions[0].Uid)).ShouldBe("C");
        versions[1].Uid.Value.ShouldBe($"{a.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::2");
        (await NameOfAsync(ehr, versions[1].Uid)).ShouldBe("A2");
        versions[2].Uid.Value.ShouldBe($"{b.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::2");
        (await App.Store.GetVersionAsync(Tenant, ehr.EhrId, versions[2].Uid, CancellationToken.None)).ShouldNotBeNull()
            .LifecycleState.ShouldBe(OpenEhrTerms.LifecycleDeleted);
    }

    [Fact]
    public async Task GivenOnlyDeletions_WhenCommitted_ThenTheyAreCommittedWithoutAnyDecode()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");
        var counting = new RecordingReadFlatFormat();

        SdtContributionView view = (await Handler(flat: counting).HandleAsync(
            Command(ehr, SdtShape.Flat, new SdtContributionVersion(null, a.Uid, ApplicationHarness.ChangeType(Deletion))), CancellationToken.None)).Value;

        view.Contribution.Versions.ShouldHaveSingleItem().Uid.TrunkVersion.ShouldBe(2);
        counting.ReadWith.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenADeletionWithData_WhenCommitted_ThenInvalidBeforeAnyBodyIsParsedAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                Create(RawFlatBody("not json")),
                new SdtContributionVersion(FlatBody(FlatFields()), a.Uid, ApplicationHarness.ChangeType(Deletion))),
            CancellationToken.None);

        ShouldBeInvalid(result, $"versions[1]: {CommitSdtContributionHandler.DeletionWithData}");
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenACreationWithoutData_WhenCommitted_ThenInvalidAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields())), new SdtContributionVersion(null, null, ApplicationHarness.ChangeType(Creation))),
            CancellationToken.None);

        ShouldBeInvalid(result, $"versions[1]: {CommitSdtContributionHandler.DataRequired}");
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenDataOfAnotherTemplateOrShapeThanTheRequest_WhenCommitted_ThenInvalidForEachAndNoTemplateIsRead()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var store = new CountingTemplateStore(App.Store);

        OpenEhrResult<SdtContributionView> result = await Handler(templates: new TemplateCatalog(store, App.Options)).HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                Create(FlatBody(FlatFields(), "secret_other.en.v1")),
                Create(StructuredBody()),
                Create(FlatBody(FlatFields()))),
            CancellationToken.None);

        ShouldBeInvalid(
            result,
            $"versions[0]: {CommitSdtContributionHandler.OtherTemplateOrShape}",
            $"versions[1]: {CommitSdtContributionHandler.OtherTemplateOrShape}");
        store.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnOverlongTemplateIdAndManyVersions_WhenCommitted_ThenInvalidBeforeAnyPerVersionWork()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var store = new CountingTemplateStore(App.Store);
        var reads = new RecordingReadFlatFormat();
        int commits = App.UnitOfWork.Commits.Count;

        // Equal, distinct strings, so an ordinal comparison of any two reads all 100,000 characters; the bodies are not JSON,
        // so a parse would be refused with another message.
        const int length = 100_000;
        CommitSdtContributionCommand command = new(
            Tenant,
            ehr.EhrId,
            new string('t', length),
            SdtShape.Flat,
            [.. Enumerable.Range(0, 50).Select(_ => Create(new SdtBody(new string('t', length), SdtShape.Flat, "not json"u8.ToArray())))],
            AuditInput.Empty);
        CommitSdtContributionHandler handler = Handler(flat: reads, templates: new TemplateCatalog(store, App.Options));

        (OpenEhrResult<SdtContributionView> result, long allocated) = await AllocatedAsync(() => handler.HandleAsync(command, CancellationToken.None));

        ShouldBeInvalid(result, TemplateIdBound.TooLong);
        allocated.ShouldBeLessThan(64 * 1024);
        store.Reads.ShouldBeEmpty();
        reads.ReadWith.ShouldBeEmpty();
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenVersionsWhoseDataNamesAnOverlongTemplateId_WhenCommitted_ThenInvalidForEachBeforeTheyAreComparedWithTheRequest()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var store = new CountingTemplateStore(App.Store);
        string overlong = new('t', App.Options.TemplateIdMaxUtf8Bytes + 1);

        OpenEhrResult<SdtContributionView> result = await Handler(templates: new TemplateCatalog(store, App.Options)).HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                Create(FlatBody(FlatFields())),
                Create(FlatBody(FlatFields(), overlong)),
                Create(FlatBody(FlatFields("Other"), "other.en.v1")),
                Create(FlatBody(FlatFields(), overlong))),
            CancellationToken.None);

        ShouldBeInvalid(result, $"versions[1]: {TemplateIdBound.TooLong}", $"versions[3]: {TemplateIdBound.TooLong}");
        store.Reads.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(15, false)]
    public async Task GivenATemplateIdAtAndOneByteOverTheLimit_WhenCommitted_ThenOnlyTheOneOverIsRefused(int limit, bool accepted)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        SdtTemplateId.Length.ShouldBe(16);
        App.Options.TemplateIdMaxUtf8Bytes = limit;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields()))), CancellationToken.None);

        if (accepted)
        {
            result.IsSuccess.ShouldBeTrue();
        }
        else
        {
            ShouldBeInvalid(result, TemplateIdBound.TooLong);
        }
    }

    [Theory]
    [InlineData(128, false)]
    [InlineData(129, true)]
    public async Task GivenAMultibyteTemplateId_WhenCommitted_ThenTheLimitCountsUtf8BytesNotCharacters(int characters, bool refused)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        string id = new('é', characters);
        CommitSdtContributionCommand command = new(Tenant, ehr.EhrId, id, SdtShape.Flat, [Create(FlatBody(FlatFields(), id))], AuditInput.Empty);

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(command, CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        if (refused)
        {
            ShouldBeInvalid(result, TemplateIdBound.TooLong);
        }
        else
        {
            // Within the 256-byte limit: the id is looked up, and this tenant has no template of it.
            result.Problem.ShouldNotBeOfType<OpenEhrProblem.Invalid>();
        }
    }

    [Fact]
    public async Task GivenNoVersions_WhenCommitted_ThenInvalid()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(Command(ehr, SdtShape.Flat), CancellationToken.None);

        ShouldBeInvalid(result, "A contribution needs at least one version.");
    }

    [Fact]
    public async Task GivenALastVersionTheTemplateRefuses_WhenCommitted_ThenTheWholeContributionIsRefusedWithItsLabelAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        Dictionary<string, string> bad = FlatFields();
        bad[$"{SdtTemplateId}/context/start_time"] = "secret not a time";
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields("One"))), Create(FlatBody(FlatFields("Two"))), Create(FlatBody(bad))),
            CancellationToken.None);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem();
        error.ShouldBe("versions[2]: A field value is not valid for its type. (invalid-value)");
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenALastVersionThatTheStoreFindsStale_WhenCommitted_ThenTheStoreRefusesTheWholeContributionAndNothingIsStored()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");

        // Another writer moves A on after the committer found its preceding version the latest, before the store commits.
        App.UnitOfWork.BeforeNextCommit(async _ => (await UpdateAsync(ehr, a, "Concurrent")).Uid.TrunkVersion.ShouldBe(2));
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                Create(FlatBody(FlatFields("New"))),
                new SdtContributionVersion(FlatBody(FlatFields("A2")), a.Uid, ApplicationHarness.ChangeType(Modification))),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>();
        ContributionWrite refused = App.UnitOfWork.Commits[commits];
        refused.Versions.Count.ShouldBe(2);
        (await App.Store.ExistsAsync(Tenant, refused.Uid, CancellationToken.None)).ShouldBeFalse();
        (await App.Store.GetVersionedObjectAsync(Tenant, ehr.EhrId, refused.Versions[0].VersionedObjectUid, CancellationToken.None)).ShouldBeNull();
        (await NameOfAsync(ehr, ObjectVersionId.Create(a.Uid.ObjectIdPart, ApplicationHarness.SystemIdA, 2))).ShouldBe("Concurrent");
    }

    [Fact]
    public async Task GivenALastVersionDeletingAnAlreadyDeletedComposition_WhenCommitted_ThenInvalidLabelledWithItsVersionAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");
        SdtContributionView deleted = (await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, new SdtContributionVersion(null, a.Uid, ApplicationHarness.ChangeType(Deletion))), CancellationToken.None)).Value;
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                Create(FlatBody(FlatFields("New"))),
                new SdtContributionVersion(null, deleted.Contribution.Versions[0].Uid, ApplicationHarness.ChangeType(Deletion))),
            CancellationToken.None);

        ShouldBeInvalid(result, "versions[1]: The composition is already deleted.");
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenAPrecedingVersionThatIsNotTheLatest_WhenCommitted_ThenAVersionConflictNamingTheLatest()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");
        VersionView latest = await UpdateAsync(ehr, a, "A2");
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, new SdtContributionVersion(FlatBody(FlatFields("Stale")), a.Uid, ApplicationHarness.ChangeType(Modification))),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(latest.Uid.Value);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenTwoVersionsOfOneObject_WhenCommitted_ThenInvalidNamingTheEarlierVersion()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                new SdtContributionVersion(FlatBody(FlatFields("A2")), a.Uid, ApplicationHarness.ChangeType(Modification)),
                new SdtContributionVersion(null, a.Uid, ApplicationHarness.ChangeType(Deletion))),
            CancellationToken.None);

        ShouldBeInvalid(
            result,
            "versions[1]: its versioned object is already changed by versions[0]; a contribution holds one version per object.");
    }

    [Fact]
    public async Task GivenAContributionUidAlreadyCommitted_WhenTheCommandIsReplayed_ThenAlreadyExistsAndNothingMoreIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var uid = Guid.NewGuid();
        CommitSdtContributionCommand command = Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields("Once")))) with { ContributionUid = uid };
        SdtContributionView first = (await Handler().HandleAsync(command, CancellationToken.None)).Value;
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> replay = await Handler().HandleAsync(command, CancellationToken.None);

        first.Contribution.Uid.ShouldBe(uid);
        replay.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(ContributionCommitter.ContributionUidInUse));
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenATemplateReplacedByOneUnderWhichAPayloadMeansSomethingElse_WhenCommitted_ThenAConflictAfterOneCommitAgainstTheDecodedRevision()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        // The deleted composition is of the canonical test template, so the simplified-format template stays unreferenced
        // and replaceable; the deletion carries no payload, so the payload's meaning is that of versions[1].
        VersionView other = await App.CreateCompositionAsync(Tenant, ehr.EhrId);
        var recorded = new RecordingUnitOfWork(App.Store);

        OpenEhrResult<SdtContributionView> result = await Handler(ReplacingOnce(recorded, Persistent)).HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                new SdtContributionVersion(null, other.Uid, ApplicationHarness.ChangeType(Deletion)),
                Create(FlatBody(MinimalFlatFields()))),
            CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SdtRefusals.ChangedMeaning));
        recorded.Commits.Select(c => c.ExpectedTemplates.ShouldNotBeNull().ShouldHaveSingleItem())
            .ShouldBe([new KeyValuePair<string, TemplateRevision>(SdtTemplateId, TemplateRevision.Of(OptXml))]);
        await ShouldHaveStoredNothingAsync(recorded);
        (await App.Store.GetVersionAsync(Tenant, ehr.EhrId, other.Uid, CancellationToken.None)).ShouldNotBeNull().LifecycleState
            .ShouldNotBe(OpenEhrTerms.LifecycleDeleted);
    }

    [Fact]
    public async Task GivenATemplateReplacedByConformingTextBeforeTheCommit_WhenCommitted_ThenEveryPayloadIsDecodedAgainAndCommittedAgainstTheNewRevision()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);
        var reading = new RecordingReadFlatFormat();

        SdtContributionView view = (await Handler(ReplacingOnce(recorded, Conforming), reading).HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields("One"))), Create(FlatBody(MinimalFlatFields("Two")))),
            CancellationToken.None)).Value;

        view.Contribution.Versions.Count.ShouldBe(2);
        reading.ReadWith.Count.ShouldBe(2 * TemplateCheckedCommit.MaxAttempts);
        reading.ReadWith[2].ShouldNotBeSameAs(reading.ReadWith[0]);
        reading.ReadWith[3].ShouldBeSameAs(reading.ReadWith[2]);
        recorded.Commits.Select(c => c.ExpectedTemplates.ShouldNotBeNull().ShouldHaveSingleItem()).ShouldBe(
            [
                new KeyValuePair<string, TemplateRevision>(SdtTemplateId, TemplateRevision.Of(OptXml)),
                new KeyValuePair<string, TemplateRevision>(SdtTemplateId, TemplateRevision.Of(Conforming)),
            ]);
        view.Warnings.ShouldBe([new SdtWarningCount("defaulted-time", 1)]);
    }

    [Fact]
    public async Task GivenTheCallerRewritingItsVersionsWhileTheFirstAttemptIsAtTheStore_WhenATemplateChangeIsRetried_ThenTheCommittedVersionsAreTheOriginalDescriptors()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        // The modified composition is of the canonical test template, so the simplified-format template stays unreferenced
        // and replaceable.
        VersionView other = await App.CreateCompositionAsync(Tenant, ehr.EhrId);
        var description = new DvText { Value = "Original" };
        var preceding = new ObjectVersionId { Value = other.Uid.Value };
        List<SdtContributionVersion> versions =
        [
            new(FlatBody(FlatFields("One")), null, ApplicationHarness.ChangeType(Creation) with { Description = description }),
            new(FlatBody(FlatFields("Two")), preceding, ApplicationHarness.ChangeType(Modification) with { Description = description }),
        ];
        var recorded = new RecordingUnitOfWork(App.Store);
        bool rewritten = false;
        var racing = new InterleavingUnitOfWork(recorded, async () =>
        {
            if (rewritten)
            {
                return;
            }

            // The caller rewrites what its list holds while the first attempt is at the store, which finds the template changed.
            rewritten = true;
            description.Value = "Rewritten";
            preceding.Value = $"{Guid.NewGuid():D}::{ApplicationHarness.SystemIdA}::1";
            versions[0] = new(FlatBody(FlatFields("Replaced")), null, ApplicationHarness.ChangeType(Creation) with { Description = new DvText { Value = "Replaced" } });
            (await App.Store.ReplaceAsync(Tenant, Record(SdtTemplateId, Conforming), CancellationToken.None))
                .ShouldBeOfType<TemplateChangeResult.Replaced>();
        });

        OpenEhrResult<SdtContributionView> result = await Handler(racing).HandleAsync(
            new CommitSdtContributionCommand(Tenant, ehr.EhrId, SdtTemplateId, SdtShape.Flat, versions, AuditInput.Empty), CancellationToken.None);

        result.ToString().ShouldStartWith("Success(");
        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        IReadOnlyList<ContributionVersionRef> committed = result.Value.Contribution.Versions;
        committed[1].Uid.Value.ShouldBe($"{other.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::2");
        (await NameOfAsync(ehr, committed[0].Uid)).ShouldBe("One");
        (await NameOfAsync(ehr, committed[1].Uid)).ShouldBe("Two");
        foreach (ContributionVersionRef version in committed)
        {
            (await App.Store.GetVersionAsync(Tenant, ehr.EhrId, version.Uid, CancellationToken.None)).ShouldNotBeNull()
                .CommitAudit.Description.ShouldNotBeNull().Value.ShouldBe("Original");
        }
    }

    [Fact]
    public async Task GivenTwoPayloads_WhenAPayloadsCanonicalJsonIsExactlyItsShareOfTheOutputBudget_ThenItIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var sizing = new SizingFirstReadFlatFormat(32 * 1024 * 1024);

        OpenEhrResult<SdtContributionView> result = await Handler(flat: sizing).HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields("One"))), Create(FlatBody(FlatFields("Two")))), CancellationToken.None);

        result.ToString().ShouldStartWith("Success(");
        (await NameOfAsync(ehr, result.Value.Contribution.Versions[0].Uid)).ShouldNotBeNull().Length.ShouldBe(sizing.NameLength);
    }

    [Fact]
    public async Task GivenTwoPayloads_WhenAPayloadsCanonicalJsonIsOneByteOverItsShareOfTheOutputBudget_ThenTheLabelledContentRefusal()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var sizing = new SizingFirstReadFlatFormat((32 * 1024 * 1024) + 1);
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler(flat: sizing).HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields("One"))), Create(FlatBody(FlatFields("Two")))), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[0]: {CanonicalSnapshot.TooLarge}"]);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenThreePayloadsAndADeletion_WhenCommitted_ThenEachPayloadIsReadWithAThirdOfTheBudgetAndOneClock()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView a = await CreateAsync(ehr, "A");
        App.Time.Now = new DateTimeOffset(2026, 12, 19, 1, 2, 3, TimeSpan.Zero);
        var reading = new RecordingReadFlatFormat();

        _ = (await Handler(flat: reading).HandleAsync(
            Command(
                ehr,
                SdtShape.Flat,
                Create(FlatBody(FlatFields("One"))),
                new SdtContributionVersion(null, a.Uid, ApplicationHarness.ChangeType(Deletion)),
                Create(FlatBody(FlatFields("Two"))),
                Create(FlatBody(FlatFields("Three")))),
            CancellationToken.None)).Value;

        reading.ReadWithOptions.Count.ShouldBe(3);
        reading.ReadWithOptions.ShouldAllBe(options =>
            options.MaxWorkUnits == 2_666_666 && options.MaxNodes == 133_333 && options.MaxTextCharacters == 22_369_621L
            && options.MaxOutputBytes == 22_369_621);
        reading.ReadWithOptions.Select(options => options.Clock.GetUtcNow()).Distinct().ShouldBe([App.Time.Now]);
    }

    [Fact]
    public async Task GivenBodiesOfExactlyTheAggregateLimit_WhenCommitted_ThenTheyAreParsed()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int half = (int)(ParsedSdtBody.MaxBytes / 2);

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, Create(Spaces(half)), Create(Spaces(half))), CancellationToken.None);

        ShouldBeInvalid(result, $"versions[0]: {SdtRefusals.MalformedBody}");
    }

    [Fact]
    public async Task GivenBodiesOneByteOverTheAggregateLimit_WhenCommitted_ThenInvalidBeforeAnyBodyIsParsed()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int half = (int)(ParsedSdtBody.MaxBytes / 2);

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, Create(Spaces(half)), Create(Spaces(half + 1))), CancellationToken.None);

        ShouldBeInvalid(result, CommitSdtContributionHandler.TooMuchData);
    }

    [Fact]
    public async Task GivenBodiesOverTheAggregateLimitWithCostlyAudits_WhenCommitted_ThenTooMuchDataWithoutResolvingAnyAudit()
    {
        // Resolving an audit copies its description through canonical JSON: two 1 Mi-character descriptions would cost
        // several MiB. The cheap refusal is answered first, so the costly audits allocate no more than empty ones.
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int half = (int)(ParsedSdtBody.MaxBytes / 2);
        SdtBody[] bodies = [Spaces(half), Spaces(half + 1)];
        AuditInput costly = Costly(1024 * 1024);

        (OpenEhrResult<SdtContributionView> result, long extra) = await ExtraAllocationOfAuditsAsync(ehr, bodies, costly);

        ShouldBeInvalid(result, CommitSdtContributionHandler.TooMuchData);
        extra.ShouldBeLessThan(64 * 1024);
    }

    [Fact]
    public async Task GivenMorePayloadsThanTheLimitWithCostlyAudits_WhenCommitted_ThenTooManyPayloadsWithoutResolvingAnyAudit()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        SdtBody one = Spaces(1);
        SdtBody[] bodies = [.. Enumerable.Repeat(one, SdtFormatOptionsFactory.MaxPayloads + 1)];

        (OpenEhrResult<SdtContributionView> result, long extra) = await ExtraAllocationOfAuditsAsync(ehr, bodies, Costly(64));

        ShouldBeInvalid(result, CommitSdtContributionHandler.TooManyPayloads);
        extra.ShouldBeLessThan(64 * 1024);
    }

    [Fact]
    public async Task GivenTheRequestCanceledWhileTheFirstPayloadIsDecoded_WhenCommitted_ThenCanceledWithTheNextPayloadNeverReadAndNothingCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int commits = App.UnitOfWork.Commits.Count;
        using var cancellation = new CancellationTokenSource();
        var canceling = new RecordingReadFlatFormat(afterRead: cancellation.Cancel);

        await Should.ThrowAsync<OperationCanceledException>(() => Handler(flat: canceling).HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields("One"))), Create(FlatBody(FlatFields("Two")))), cancellation.Token));

        canceling.ReadWith.Count.ShouldBe(1);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenPayloadsCompletedFromTheContext_WhenCommitted_ThenTheirWarningsAreCountedTogetherByCode()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        SdtContributionView view = (await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(MinimalFlatFields("One"))), Create(FlatBody(FlatFields("Two"))), Create(FlatBody(MinimalFlatFields("Three")))),
            CancellationToken.None)).Value;

        view.Warnings.ShouldBe([new SdtWarningCount("defaulted-time", 2)]);
    }

    [Fact]
    public async Task GivenAnUnknownKeyInALaterPayload_WhenCommitted_ThenInvalidLabelledWithItsVersionQuotingNoKeyValueOrTemplate()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        Dictionary<string, string> fields = FlatFields();
        fields[$"{SdtTemplateId}/secret_key_text"] = "secret value text";
        int commits = App.UnitOfWork.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            Command(ehr, SdtShape.Flat, Create(FlatBody(FlatFields())), Create(FlatBody(fields))), CancellationToken.None);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldBe("versions[1]: The body has a field the template does not have. (unknown-key)");
        foreach (string echoed in (string[])["secret_key_text", "secret value text", SdtTemplateId])
        {
            error.ShouldNotContain(echoed, Case.Insensitive);
        }

        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenATemplateIdTheTenantDoesNotHave_WhenCommitted_ThenUnprocessableLabelledWithTheFirstPayloadWithoutTheId()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        const string Unknown = "secret_template.en.v1";

        OpenEhrResult<SdtContributionView> result = await Handler().HandleAsync(
            new CommitSdtContributionCommand(
                Tenant, ehr.EhrId, Unknown, SdtShape.Flat, [Create(FlatBody(FlatFields(), Unknown)), Create(FlatBody(FlatFields(), Unknown))], AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[0]: {SdtRefusals.UnknownTemplate}"]);
    }

    [Fact]
    public async Task GivenAnEhrWithADirectory_WhenADatalessSdtVersionDeletesTheDirectory_ThenInvalidKindMismatchAndTheDirectoryIsKept()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var directoryCapable = new RecordingFolderUnitOfWork(App.Store);
        ObjectVersionId directory = await CreateDirectoryAsync(ehr, directoryCapable);
        int commits = directoryCapable.Commits.Count;

        OpenEhrResult<SdtContributionView> result = await Handler(directoryCapable).HandleAsync(
            Command(ehr, SdtShape.Flat, new SdtContributionVersion(null, directory, ApplicationHarness.ChangeType(Deletion))), CancellationToken.None);

        ShouldBeInvalid(result, $"versions[0]: {DirectoryKindMismatch}");
        directoryCapable.Commits.Count.ShouldBe(commits);
        await ShouldHaveKeptTheDirectoryAsync(ehr, directory);
    }

    [Fact]
    public async Task GivenAValidFirstVersion_WhenTheLastDatalessSdtVersionDeletesTheDirectory_ThenInvalidLabelledWithItsIndexAndNothingIsWritten()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var directoryCapable = new RecordingFolderUnitOfWork(App.Store);
        ObjectVersionId directory = await CreateDirectoryAsync(ehr, directoryCapable);
        int commits = directoryCapable.Commits.Count;
        var contributionUid = Guid.NewGuid();

        OpenEhrResult<SdtContributionView> result = await Handler(directoryCapable).HandleAsync(
            new CommitSdtContributionCommand(
                Tenant,
                ehr.EhrId,
                SdtTemplateId,
                SdtShape.Flat,
                [Create(FlatBody(FlatFields("One"))), new SdtContributionVersion(null, directory, ApplicationHarness.ChangeType(Deletion))],
                AuditInput.Empty,
                contributionUid),
            CancellationToken.None);

        ShouldBeInvalid(result, $"versions[1]: {DirectoryKindMismatch}");
        directoryCapable.Commits.Count.ShouldBe(commits);
        (await App.Store.ExistsAsync(Tenant, contributionUid, CancellationToken.None)).ShouldBeFalse();
        await ShouldHaveKeptTheDirectoryAsync(ehr, directory);
    }

    // Creates the EHR's directory by a canonical contribution through a directory-capable unit of work, as a directory-capable storage would hold it.
    private async Task<ObjectVersionId> CreateDirectoryAsync(EhrView ehr, RecordingFolderUnitOfWork directoryCapable)
    {
        App.Time.Advance(TimeSpan.FromMinutes(1));
        var canonical = new CommitContributionHandler(
            App.Store, App.Store, App.Store, directoryCapable, App.SystemIds, App.Options, App.Time, App.Templates, App.CodeMemberships, new DirectoryGuardrailOptions());
        ContributionView contribution = (await canonical.HandleAsync(
            new CommitContributionCommand(
                Tenant, ehr.EhrId, [new ContributionVersionInput(OpenEhrTestRm.Folder(), null, ApplicationHarness.ChangeType(Creation))], AuditInput.Empty),
            CancellationToken.None)).Value;
        ContributionVersionRef version = contribution.Versions.ShouldHaveSingleItem();
        version.Kind.ShouldBe(VersionedObjectKind.Folder);
        return version.Uid;
    }

    private async Task ShouldHaveKeptTheDirectoryAsync(EhrView ehr, ObjectVersionId directory)
    {
        VersionRecord latest = (await App.Store.GetLatestVersionAsync(Tenant, ehr.EhrId, Guid.Parse(directory.ObjectIdPart), CancellationToken.None)).ShouldNotBeNull();
        latest.Uid.Value.ShouldBe(directory.Value);
        latest.Kind.ShouldBe(VersionedObjectKind.Folder);
        latest.IsDeleted.ShouldBeFalse();
        (await App.Store.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(Guid.Parse(directory.ObjectIdPart));
    }

    private static SdtContributionVersion Create(SdtBody body) => new(body, null, ApplicationHarness.ChangeType(Creation));

    private static SdtBody Spaces(int length) => new(SdtTemplateId, SdtShape.Flat, Encoding.UTF8.GetBytes(new string(' ', length)));

    // A creation's audit whose resolution copies a committer and a description of length characters through canonical JSON.
    private static AuditInput Costly(int length) => CostlyAudit(length) with { ChangeType = ApplicationHarness.ChangeType(Creation).ChangeType };

    // The answer to creations of bodies with the costly audit, and the bytes its handling allocates on this thread beyond the
    // same creations with only a change type: the least costly run less the least plain run, over several interleaved pairs.
    // Which code the JIT runs changes at moments no test controls, and with tiered PGO (or tiered compilation) disabled the
    // runs are stable, so a tier change inflates the run it lands in; an instrumented code version boxing a value per
    // version is the likely, not a proven, source. Each least is of runs that do the same work, so an inflated run of
    // either kind cannot lower the other's least and hide an excess, while an audit resolved before the refusal costs
    // every costly run, so it raises the costly least.
    private async Task<(OpenEhrResult<SdtContributionView> Result, long Extra)> ExtraAllocationOfAuditsAsync(EhrView ehr, SdtBody[] bodies, AuditInput costly)
    {
        const int Pairs = 5;
        CommitSdtContributionHandler handler = Handler();
        AuditInput plain = ApplicationHarness.ChangeType(Creation);
        CommitSdtContributionCommand withPlain = Command(ehr, SdtShape.Flat, [.. bodies.Select(body => new SdtContributionVersion(body, null, plain))]);
        CommitSdtContributionCommand withCostly = Command(ehr, SdtShape.Flat, [.. bodies.Select(body => new SdtContributionVersion(body, null, costly))]);
        _ = await handler.HandleAsync(withPlain, CancellationToken.None);

        OpenEhrResult<SdtContributionView>? result = null;
        long leastPlain = long.MaxValue;
        long leastCostly = long.MaxValue;
        for (int pair = 0; pair < Pairs; pair++)
        {
            (_, long plainBytes) = await AllocatedAsync(() => handler.HandleAsync(withPlain, CancellationToken.None));
            (result, long costlyBytes) = await AllocatedAsync(() => handler.HandleAsync(withCostly, CancellationToken.None));
            leastPlain = Math.Min(leastPlain, plainBytes);
            leastCostly = Math.Min(leastCostly, costlyBytes);
        }

        return (result!, leastCostly - leastPlain);
    }

    private static CommitSdtContributionCommand Command(EhrView ehr, SdtShape shape, params SdtContributionVersion[] versions) =>
        new(Tenant, ehr.EhrId, SdtTemplateId, shape, versions, AuditInput.Empty);

    private static void ShouldBeInvalid(OpenEhrResult<SdtContributionView> result, params string[] errors) =>
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(errors);

    private static TemplateRecord Record(string templateId, string optXml) =>
        new(templateId, optXml, "Test", OpenEhrTestRm.CompositionArchetypeId, new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));

    private CommitSdtContributionHandler Handler(IOpenEhrUnitOfWork? unitOfWork = null, IFlatFormat? flat = null, TemplateCatalog? templates = null) =>
        new(
            App.Store,
            App.Store,
            App.Store,
            unitOfWork ?? App.UnitOfWork,
            App.SystemIds,
            App.Options,
            App.Time,
            templates ?? App.Templates,
            App.CodeMemberships,
            flat ?? new FlatFormat(),
            new StructuredFormat(),
            _fixture.SdtOptions);

    private InterleavingUnitOfWork ReplacingOnce(IOpenEhrUnitOfWork inner, string optXml)
    {
        bool done = false;
        return new InterleavingUnitOfWork(inner, async () =>
        {
            if (!done)
            {
                done = true;
                (await App.Store.ReplaceAsync(Tenant, Record(SdtTemplateId, optXml), CancellationToken.None))
                    .ShouldBeOfType<TemplateChangeResult.Replaced>();
            }
        });
    }

    private async Task<VersionView> CreateAsync(EhrView ehr, string name) =>
        (await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields(name)), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value.Version;

    private async Task<VersionView> UpdateAsync(EhrView ehr, VersionView preceding, string name) =>
        (await _fixture.UpdateHandler().HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(preceding.Uid.ObjectIdPart), preceding.Uid, FlatBody(FlatFields(name)), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value.Version;

    private async Task<string?> NameOfAsync(EhrView ehr, ObjectVersionId uid) =>
        (await App.Store.GetVersionAsync(Tenant, ehr.EhrId, uid, CancellationToken.None)).ShouldNotBeNull()
            .Data.ShouldBeOfType<Composition>().Name.ShouldNotBeNull().Value;

    // Every contribution the handler submitted, and every versioned object it would have created, is absent.
    private async Task ShouldHaveStoredNothingAsync(RecordingUnitOfWork attempts)
    {
        attempts.Commits.ShouldNotBeEmpty();
        foreach (ContributionWrite attempted in attempts.Commits)
        {
            (await App.Store.ExistsAsync(Tenant, attempted.Uid, CancellationToken.None)).ShouldBeFalse();
            foreach (VersionWrite version in attempted.Versions.Where(version => version.Data is not null && version.Uid.TrunkVersion == 1))
            {
                (await App.Store.GetVersionedObjectAsync(Tenant, attempted.EhrId, version.VersionedObjectUid, CancellationToken.None)).ShouldBeNull();
            }
        }
    }

    /// <summary>
    /// Reads FLAT, keeping the web template and options of every read, and runs an action after each read, as a client
    /// abandoning the request while the codec runs could.
    /// </summary>
    private sealed class RecordingReadFlatFormat(System.Action? afterRead = null) : IFlatFormat
    {
        private readonly FlatFormat _inner = new();
        private readonly List<WebTemplate> _readWith = [];
        private readonly List<SdtFormatOptions> _readWithOptions = [];

        public IReadOnlyList<WebTemplate> ReadWith => _readWith;

        public IReadOnlyList<SdtFormatOptions> ReadWithOptions => _readWithOptions;

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            _readWith.Add(webTemplate);
            _readWithOptions.Add(options.ShouldNotBeNull());
            afterRead?.Invoke();
            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }

    /// <summary>
    /// Reads FLAT, then gives the first composition read a name of the length that makes its canonical JSON, without a root
    /// uid, exactly <c>bytes</c> long, as a body naming a composition at length could; later reads are left as read.
    /// </summary>
    private sealed class SizingFirstReadFlatFormat(int bytes) : IFlatFormat
    {
        private readonly FlatFormat _inner = new();
        private int _reads;

        public int NameLength { get; private set; }

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            if (++_reads == 1)
            {
                Composition composition = read.Composition.ShouldNotBeNull();
                composition.Uid.ShouldBeNull();
                composition.Name.ShouldNotBeNull().Value = string.Empty;
                NameLength = bytes - OpenEhrJson.SerializeToUtf8Bytes(composition).Length;
                composition.Name.Value = new string('x', NameLength);
            }

            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }
}
