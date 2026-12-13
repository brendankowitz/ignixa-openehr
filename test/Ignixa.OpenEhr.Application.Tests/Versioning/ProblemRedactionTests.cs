// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// A problem message names the field and the rule it breaks, never the value the client submitted: uids, codes,
/// terminology ids and times sent by a client may carry patient data, and the messages reach responses and logs. Each
/// site is exercised with a malformed value and with a well-formed one that does not match.
/// </summary>
public sealed class ProblemRedactionTests
{
    private const string Marker = "Zq7Secret";

    // The keys under which a caller's list that is also a dictionary presents its elements: one that reads as an index.
    private const long NumericKey = 4242424242;
    private const string TextKey = Marker + "Key";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly Guid Elsewhere = Guid.Parse("5d0c2a8e-2f61-4b55-9a1e-7f3b9c4d2e10");

    // DV_DATE_TIME.accuracy is typed object in the CLR, so an in-process caller can hang any RM object there, here a
    // TRANSLATION_DETAILS whose author Hash has null entries under the caller's keys; the serializer rejects it where it
    // hangs (a DV_DURATION slot), before reaching a key. The keys are the caller's data: one with path punctuation, one
    // indistinguishable from a list index.
    private static readonly string[] KeyedEntries = [Marker + "]/name[0", "4242424242"];
    private readonly ApplicationHarness _app = new();

    public static TheoryData<string> BodyUids => new()
    {
        $"{Elsewhere:D}::ignixa-openehr::1",
        $"{Marker}::ignixa-openehr::1",
        Marker,
    };

    [Theory]
    [MemberData(nameof(BodyUids))]
    public async Task GivenCompositionUidNotNamingTheTarget_WhenUpdating_ThenTheErrorNamesNeitherUid(string bodyUid)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        Guid target = Guid.Parse(first.Uid.ObjectIdPart);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, target, first.Uid, WithUid(OpenEhrTestRm.Composition(), bodyUid), AuditInput.Empty),
            CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), bodyUid, Elsewhere.ToString("D"), Marker, target.ToString("D"));
    }

    [Theory]
    [MemberData(nameof(BodyUids))]
    public async Task GivenEhrStatusUidNotNamingTheStatus_WhenUpdating_ThenTheErrorNamesNeitherUid(string bodyUid)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, WithUid(OpenEhrTestRm.EhrStatus(), bodyUid), AuditInput.Empty),
            CancellationToken.None);

        ShouldNotEcho(
            result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), bodyUid, Elsewhere.ToString("D"), Marker, ehr.EhrStatus.Uid.ObjectIdPart);
    }

    [Theory]
    [MemberData(nameof(BodyUids))]
    public async Task GivenContributionVersionUidNotNamingTheTarget_WhenCommitting_ThenTheErrorNamesNeitherUid(string bodyUid)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(WithUid(OpenEhrTestRm.Composition(), bodyUid), first.Uid, ApplicationHarness.ChangeType("251")));

        ShouldNotEcho(
            result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), bodyUid, Elsewhere.ToString("D"), Marker, first.Uid.ObjectIdPart);
    }

    [Fact]
    public async Task GivenChangeTypeInAnotherTerminology_WhenCreating_ThenTheErrorNamesNoSubmittedPart()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, new AuditInput(ChangeType: Coded("Term")));

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), Marker);
    }

    [Fact]
    public async Task GivenLifecycleStateInAnotherTerminology_WhenCreating_ThenTheErrorNamesNoSubmittedPart()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, new AuditInput(LifecycleState: Coded("Term")));

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), Marker);
    }

    [Theory]
    [InlineData("251")]
    [InlineData(Marker + "Code")]
    public async Task GivenChangeTypeContradictingACreate_WhenCreating_ThenTheErrorDoesNotNameTheCode(string code)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(
            ehr.EhrId, new AuditInput(ChangeType: ApplicationHarness.OpenEhrCoded(code, Marker + "Rubric")));

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), code, Marker);
    }

    [Theory]
    [InlineData("523")]
    [InlineData(Marker + "Code")]
    public async Task GivenLifecycleStateNotAllowedForACreate_WhenCreating_ThenTheErrorDoesNotNameTheCode(string code)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(
            ehr.EhrId, new AuditInput(LifecycleState: ApplicationHarness.OpenEhrCoded(code, Marker + "Rubric")));

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), code, Marker);
    }

    [Fact]
    public async Task GivenLifecycleStateOtherThanDeletedForADelete_WhenDeleting_ThenTheErrorDoesNotNameTheCode()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(
                Tenant, ehr.EhrId, first.Uid, new AuditInput(LifecycleState: ApplicationHarness.OpenEhrCoded("553", Marker))),
            CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), "553", Marker);
    }

    [Theory]
    [InlineData("999")]
    [InlineData(Marker + "Code")]
    public async Task GivenUnknownChangeTypeCode_WhenCommittingAContribution_ThenNeitherAuditErrorNamesTheCode(string code)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType(code, Marker))],
                ApplicationHarness.ChangeType(code, Marker)),
            CancellationToken.None);

        OpenEhrProblem.Invalid invalid = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        invalid.Errors.Count.ShouldBe(2);
        ShouldNotEcho(invalid, code, Marker);
    }

    [Theory]
    [InlineData(Marker + "::a::b::c")]
    [InlineData(Marker)]
    [InlineData(Marker + "::ignixa-openehr::1")]
    [InlineData("0d3f8a3c-1b0e-4d5e-8f6a-2b9c7e1d4a5f::ignixa-openehr::1")]
    [InlineData("0d3f8a3c-1b0e-4d5e-8f6a-2b9c7e1d4a5f")]
    public async Task GivenUidBasedIdThatIsMalformedOrUnknown_WhenGettingComposition_ThenTheProblemDoesNotNameIt(string uidBasedId)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, uidBasedId, null), CancellationToken.None);

        ShouldNotEcho(result.Problem, uidBasedId, Marker, "0d3f8a3c-1b0e-4d5e-8f6a-2b9c7e1d4a5f", ehr.EhrId.ToString("D"));
    }

    [Fact]
    public async Task GivenVersionUidOfAnExistingCompositionThatDoesNotExist_WhenGettingComposition_ThenTheProblemDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        string missing = $"{first.Uid.ObjectIdPart}::ignixa-openehr::9";

        OpenEhrResult<VersionView> result = await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, missing, null), CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>(), missing, first.Uid.ObjectIdPart);
    }

    [Fact]
    public async Task GivenTimeBeforeTheFirstVersion_WhenGettingComposition_ThenTheProblemDoesNotNameTheTime()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var time = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

        OpenEhrResult<VersionView> result = await _app.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, first.Uid.ObjectIdPart, time), CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>(), "2001", first.Uid.ObjectIdPart);
    }

    [Theory]
    [InlineData(Marker)]
    [InlineData(Marker + "::ignixa-openehr::1")]
    [InlineData("0d3f8a3c-1b0e-4d5e-8f6a-2b9c7e1d4a5f::ignixa-openehr::1.2.3")]
    public async Task GivenPrecedingVersionUidThatIsMalformedOrNotOfThisServer_WhenDeleting_ThenTheErrorDoesNotNameIt(string preceding)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, new ObjectVersionId { Value = preceding }, AuditInput.Empty),
            CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), preceding, Marker, "0d3f8a3c-1b0e-4d5e-8f6a-2b9c7e1d4a5f");
    }

    [Fact]
    public async Task GivenMalformedVersionUid_WhenGettingAVersion_ThenTheErrorDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await _app.GetVersion.HandleAsync(
            new GetVersionQuery(Tenant, ehr.EhrId, VersionedObjectKind.EhrStatus, null, new ObjectVersionId { Value = Marker }, null),
            CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), Marker);
    }

    [Fact]
    public async Task GivenUnknownCompositionUid_WhenGettingItsVersionedObject_ThenTheProblemDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionedObjectView> result = await _app.GetVersionedObject.HandleAsync(
            new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, Elsewhere), CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>(), Elsewhere.ToString("D"), ehr.EhrId.ToString("D"));
    }

    [Fact]
    public async Task GivenStalePrecedingVersion_WhenUpdatingOrDeleting_ThenTheProblemsNameNoVersionUid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        await _app.UpdateCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> update = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);
        OpenEhrResult<VersionView> delete = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, first.Uid, AuditInput.Empty), CancellationToken.None);
        OpenEhrResult<ContributionView> contribution = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), first.Uid, ApplicationHarness.ChangeType("251")));

        ShouldNotEcho(update.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>(), first.Uid.ObjectIdPart);
        ShouldNotEcho(delete.Problem.ShouldBeOfType<OpenEhrProblem.NotLatest>(), first.Uid.ObjectIdPart);
        ShouldNotEcho(contribution.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>(), first.Uid.ObjectIdPart);
    }

    [Fact]
    public async Task GivenPrecedingVersionOfAnUnknownObject_WhenUpdating_ThenTheProblemDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        ObjectVersionId preceding = ObjectVersionId.Create(Elsewhere.ToString("D"), ApplicationHarness.SystemIdA, 1);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Elsewhere, preceding, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>(), Elsewhere.ToString("D"), ehr.EhrId.ToString("D"));
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenDeletingItAgain_ThenTheErrorDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        VersionView deleted = await _app.DeleteCompositionAsync(Tenant, ehr.EhrId, first.Uid);

        OpenEhrResult<VersionView> result = await _app.DeleteComposition.HandleAsync(
            new DeleteCompositionCommand(Tenant, ehr.EhrId, deleted.Uid, AuditInput.Empty), CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), first.Uid.ObjectIdPart);
    }

    [Fact]
    public async Task GivenEhrStatusContentForACompositionVersion_WhenCommittingAContribution_ThenTheErrorDoesNotNameTheObject()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), first.Uid, ApplicationHarness.ChangeType("251")));

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>(), first.Uid.ObjectIdPart);
    }

    [Fact]
    public async Task GivenTwoVersionsOfOneObject_WhenCommittingAContribution_ThenTheErrorNamesTheIndicesNotTheObject()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        var update = new ContributionVersionInput(OpenEhrTestRm.Composition(), first.Uid, ApplicationHarness.ChangeType("251"));

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, update, update);

        OpenEhrProblem.Invalid invalid = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        invalid.Errors.ShouldHaveSingleItem().ShouldStartWith("versions[1]: ");
        ShouldNotEcho(invalid, first.Uid.ObjectIdPart);
    }

    [Fact]
    public async Task GivenUsedContributionUid_WhenReused_ThenTheProblemDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var command = new CommitContributionCommand(
            Tenant,
            ehr.EhrId,
            [new ContributionVersionInput(OpenEhrTestRm.Composition(), null, ApplicationHarness.ChangeType("249"))],
            AuditInput.Empty,
            Elsewhere);
        (await _app.CommitContribution.HandleAsync(command, CancellationToken.None)).IsSuccess.ShouldBeTrue();

        OpenEhrResult<ContributionView> replay = await _app.CommitContribution.HandleAsync(command, CancellationToken.None);

        ShouldNotEcho(replay.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>(), Elsewhere.ToString("D"));
    }

    [Fact]
    public async Task GivenUnknownContributionUid_WhenGettingIt_ThenTheProblemDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await _app.GetContribution.HandleAsync(
            new GetContributionQuery(Tenant, ehr.EhrId, Elsewhere), CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>(), Elsewhere.ToString("D"), ehr.EhrId.ToString("D"));
    }

    [Fact]
    public async Task GivenEhrIdInUse_WhenCreatingAnEhrWithIt_ThenTheProblemDoesNotNameIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<EhrView> result = await _app.CreateEhrWithId.HandleAsync(
            new CreateEhrWithIdCommand(Tenant, ehr.EhrId, null, AuditInput.Empty), CancellationToken.None);

        ShouldNotEcho(result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>(), ehr.EhrId.ToString("D"));
    }

    [Fact]
    public async Task GivenCompositionWithANullEntryUnderAKeyedAttribute_WhenCreating_ThenTheErrorNamesTheAttributeButNotTheKey()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.Context = new EventContext
        {
            StartTime = WithKeyedNullEntries(),
            Setting = ApplicationHarness.OpenEhrCoded("238", "other care"),
        };

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, composition, AuditInput.Empty), CancellationToken.None);

        OpenEhrProblem.Unprocessable unprocessable = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>();
        ShouldNotEcho(unprocessable, KeyedEntries);
        unprocessable.Errors.ShouldHaveSingleItem().ShouldStartWith("/context/start_time/accuracy: ");
    }

    [Fact]
    public async Task GivenEhrStatusWithANullEntryUnderAKeyedAttribute_WhenUpdating_ThenTheErrorKeepsTheIndexButNotTheKey()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.OtherDetails = new ItemTree
        {
            Name = new DvText { Value = "Tree" },
            ArchetypeNodeId = "at0001",
            Items = [new Element { Name = new DvText { Value = "When" }, ArchetypeNodeId = "at0002", Value = WithKeyedNullEntries() }],
        };

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        OpenEhrProblem.Unprocessable unprocessable = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>();
        ShouldNotEcho(unprocessable, KeyedEntries);
        unprocessable.Errors.ShouldHaveSingleItem().ShouldStartWith("/other_details/items[0]/value/accuracy: ");
    }

    [Fact]
    public async Task GivenItemTreeItemsListThatIsAlsoADictionary_WhenUpdatingTheEhrStatus_ThenTheErrorsKeepTheIndicesButNotTheKeysAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        EhrStatus status = OpenEhrTestRm.EhrStatus();
        status.OtherDetails = new ItemTree
        {
            Name = new DvText { Value = "Tree" },
            ArchetypeNodeId = "at0001",

            // Elements without their mandatory name.
            Items = new KeyedList<Item>((NumericKey, new Element { ArchetypeNodeId = "at0002" }), (TextKey, new Element { ArchetypeNodeId = "at0003" })),
        };
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await _app.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None);

        OpenEhrProblem.Unprocessable unprocessable = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>();
        ShouldNotEcho(unprocessable, NumericKey.ToString(CultureInfo.InvariantCulture), TextKey);
        unprocessable.Errors.Count.ShouldBe(2);
        unprocessable.Errors[0].ShouldStartWith("/other_details/items[0]/name: ");
        unprocessable.Errors[1].ShouldStartWith("/other_details/items[1]/name: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCommitterIdentifiersListThatIsAlsoADictionary_WhenCreatingAComposition_ThenTheErrorsKeepTheIndicesButNotTheKeysAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var committer = new PartyIdentified
        {
            Name = "Dr Keyed",

            // Identifiers without their mandatory id.
            Identifiers = new KeyedList<DvIdentifier>((NumericKey, new DvIdentifier { Type = "MRN" }), (TextKey, new DvIdentifier { Type = "MRN" })),
        };
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, new AuditInput(Committer: committer));

        OpenEhrProblem.Invalid invalid = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        ShouldNotEcho(invalid, NumericKey.ToString(CultureInfo.InvariantCulture), TextKey);
        invalid.Errors.Count.ShouldBe(2);
        invalid.Errors[0].ShouldStartWith("committer/identifiers[0]/id: ");
        invalid.Errors[1].ShouldStartWith("committer/identifiers[1]/id: ");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }


    private static DvDateTime WithKeyedNullEntries() =>
        new()
        {
            Value = "2026-01-01T00:00:00Z",
            Accuracy = new TranslationDetails
            {
                Language = new CodePhrase { TerminologyId = new TerminologyId { Value = "ISO_639-1" }, CodeString = "en" },
                Author = KeyedEntries.ToDictionary(key => key, string (_) => null!),
            },
        };

    private static DvCodedText Coded(string suffix) =>
        new()
        {
            Value = Marker + "Rubric",
            DefiningCode = new CodePhrase
            {
                TerminologyId = new TerminologyId { Value = Marker + suffix },
                CodeString = Marker + "Code",
            },
        };

    private static T WithUid<T>(T content, string uid)
        where T : Locatable
    {
        content.Uid = ObjectVersionId.TryParse(uid, out ObjectVersionId? versionUid) ? versionUid : new HierObjectId { Value = uid };
        return content;
    }

    // Only the text of a problem is checked: the structured fields (a latest version uid for the ETag, the route's EHR
    // id) are the server's to map, not messages.
    private static void ShouldNotEcho(OpenEhrProblem problem, params string[] submitted)
    {
        IReadOnlyList<string> texts = problem switch
        {
            OpenEhrProblem.Invalid invalid => invalid.Errors,
            OpenEhrProblem.Unprocessable unprocessable => unprocessable.Errors,
            OpenEhrProblem.NotFound notFound => [notFound.Message],
            OpenEhrProblem.AlreadyExists exists => [exists.Message],
            OpenEhrProblem.VersionConflict conflict => [conflict.Message],
            OpenEhrProblem.NotLatest notLatest => [notLatest.Message],
            OpenEhrProblem.NotSupported notSupported => [notSupported.Message],
            OpenEhrProblem.ServiceUnavailable unavailable => [unavailable.Message],
            _ => throw new ArgumentException($"The problem {problem.GetType().Name} has no text.", nameof(problem)),
        };
        texts.ShouldNotBeEmpty();
        foreach (string text in texts)
        {
            foreach (string value in submitted)
            {
                text.ShouldNotContain(value, Case.Insensitive);
            }
        }
    }

    private Task<OpenEhrResult<VersionView>> CreateCompositionAsync(Guid ehrId, AuditInput audit) =>
        _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehrId, OpenEhrTestRm.Composition(), audit), CancellationToken.None);

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);

    /// <summary>
    /// A list that also presents its elements as a dictionary under caller-chosen keys: an in-process caller can put one
    /// in any RM list attribute, and code that recognises a map by the runtime <see cref="IDictionary"/> sees the keys.
    /// </summary>
    private sealed class KeyedList<T> : List<T>, IDictionary
    {
        private readonly OrderedDictionary _entries = new();

        public KeyedList(params (object Key, T Value)[] entries)
        {
            foreach ((object key, T value) in entries)
            {
                Add(value);
                _entries.Add(key, value);
            }
        }

        ICollection IDictionary.Keys => _entries.Keys;

        ICollection IDictionary.Values => _entries.Values;

        bool IDictionary.IsReadOnly => true;

        bool IDictionary.IsFixedSize => true;

        object? IDictionary.this[object key]
        {
            get => _entries[key];
            set => throw new NotSupportedException();
        }

        void IDictionary.Add(object key, object? value) => throw new NotSupportedException();

        bool IDictionary.Contains(object key) => _entries.Contains(key);

        IDictionaryEnumerator IDictionary.GetEnumerator() => _entries.GetEnumerator();

        void IDictionary.Remove(object key) => throw new NotSupportedException();
    }
}
