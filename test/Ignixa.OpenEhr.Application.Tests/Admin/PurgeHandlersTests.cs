// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Admin;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Admin;

public sealed class PurgeHandlersTests
{
    private const string NoCapability = "This server's storage does not support physical delete.";
    private const string NoKey = "This server is not configured to tombstone purged data.";
    private const string InvalidActor = "The purge actor is not valid.";
    private const string InvalidReason = "The purge reason is not valid.";
    private const string InvalidUid = "versioned_object_uid is not a valid UUID.";
    private const string NoComposition = "The EHR has no composition with this uid.";
    private const string Pending = "The EHR has FHIR ingestion receipts that have not settled; retry after they do.";
    private const string OverLimit = "The purge exceeds this server's synchronous limit.";

    private static readonly TenantId TenantA = PurgeHarness.TenantA;

    private readonly PurgeHarness _harness = new();

    [Fact]
    public async Task GivenAUnitOfWorkWithoutTheCapability_WhenPurged_ThenNotSupportedBeforeTheRequestIsValidatedOrAnythingIsRead()
    {
        IOpenEhrUnitOfWork unitOfWork = Substitute.For<IOpenEhrUnitOfWork>();
        ISourceKeyDigester digester = Substitute.For<ISourceKeyDigester>();
        digester.CurrentKeyId(Arg.Any<TenantId>()).Returns("k1");
        var ehrHandler = new PurgeEhrHandler(unitOfWork, digester, new PhysicalDeleteOptions());
        var compositionHandler = new PurgeCompositionHandler(unitOfWork, digester, new PhysicalDeleteOptions());

        OpenEhrResult<PurgeView> ehr = await ehrHandler.HandleAsync(
            new PurgeEhrCommand(TenantA, Guid.NewGuid(), " ", (PurgeReason)9), CancellationToken.None);
        OpenEhrResult<PurgeView> composition = await compositionHandler.HandleAsync(
            new PurgeCompositionCommand(TenantA, Guid.NewGuid(), "not-a-uid", " ", (PurgeReason)9), CancellationToken.None);

        ehr.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NoCapability));
        composition.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NoCapability));
        unitOfWork.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNoPurgeKeyForTheTenant_WhenPurged_ThenNotSupportedBeforeTheRequestIsValidatedOrAnythingIsRead()
    {
        IPhysicalDelete store = Substitute.For<IPhysicalDelete>();
        var digester = new HmacSourceKeyDigester(NoPurgeKeys.Instance);
        var ehrHandler = new PurgeEhrHandler(store, digester, new PhysicalDeleteOptions());
        var compositionHandler = new PurgeCompositionHandler(store, digester, new PhysicalDeleteOptions());

        OpenEhrResult<PurgeView> ehr = await ehrHandler.HandleAsync(
            new PurgeEhrCommand(TenantA, Guid.NewGuid(), " ", (PurgeReason)9), CancellationToken.None);
        OpenEhrResult<PurgeView> composition = await compositionHandler.HandleAsync(
            new PurgeCompositionCommand(TenantA, Guid.NewGuid(), "not-a-uid", "admin", PurgeReason.GdprErasure), CancellationToken.None);

        ehr.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NoKey));
        composition.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NoKey));
        store.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheStoreFindsNoPurgeKeyWhenItPurges_WhenEitherPurgeRuns_ThenNotSupportedRatherThanAFailure()
    {
        IPhysicalDelete store = Substitute.For<IPhysicalDelete>();
        store.PurgeAsync(default, null!, null!, default, default)
            .ReturnsForAnyArgs(Task.FromException<PurgeResult>(new PurgeKeyUnavailableException()));
        ISourceKeyDigester digester = Substitute.For<ISourceKeyDigester>();
        digester.CurrentKeyId(Arg.Any<TenantId>()).Returns("k1");
        var ehrHandler = new PurgeEhrHandler(store, digester, new PhysicalDeleteOptions());
        var compositionHandler = new PurgeCompositionHandler(store, digester, new PhysicalDeleteOptions());

        OpenEhrResult<PurgeView> ehr = await ehrHandler.HandleAsync(
            new PurgeEhrCommand(TenantA, Guid.NewGuid(), "admin", PurgeReason.GdprErasure), CancellationToken.None);
        OpenEhrResult<PurgeView> composition = await compositionHandler.HandleAsync(
            new PurgeCompositionCommand(TenantA, Guid.NewGuid(), Guid.NewGuid().ToString("D"), "admin", PurgeReason.GdprErasure), CancellationToken.None);

        ehr.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NoKey));
        composition.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NoKey));
    }

    [Fact]
    public async Task GivenTheTenantsKeyIsRemoved_WhenPurged_ThenNotSupportedAndTheEhrStays()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);
        _harness.Keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);

        (await _harness.PurgeEhrAsync(TenantA, ehrId)).Problem.ShouldBe(new OpenEhrProblem.NotSupported(NoKey));

        (await _harness.Store.GetAsync(TenantA, ehrId, CancellationToken.None)).ShouldNotBeNull();
    }

    public static TheoryData<string> InvalidActors =>
    [
        string.Empty,
        "   ",
        "admin\n",
        "admin\u0000",
        new string('a', PurgeAudit.MaxActorIdLength + 1),
    ];

    [Theory]
    [MemberData(nameof(InvalidActors))]
    public async Task GivenAnInvalidActor_WhenPurged_ThenInvalidAndNothingIsPurged(string actorId)
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);
        Guid composition = await _harness.CreateCompositionAsync(TenantA, ehrId);

        ShouldBeInvalid((await _harness.PurgeEhrAsync(TenantA, ehrId, actorId)).Problem, InvalidActor);
        ShouldBeInvalid((await _harness.PurgeCompositionAsync(TenantA, ehrId, composition.ToString("D"), actorId)).Problem, InvalidActor);

        (await _harness.Store.GetAsync(TenantA, ehrId, CancellationToken.None)).ShouldNotBeNull();
        (await _harness.Store.GetVersionsAsync(TenantA, ehrId, composition, CancellationToken.None)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenANullActor_WhenPurged_ThenInvalid()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);

        ShouldBeInvalid((await _harness.PurgeEhrAsync(TenantA, ehrId, null!)).Problem, InvalidActor);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task GivenAnUndefinedReason_WhenPurged_ThenInvalidAndNothingIsPurged(int reason)
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);

        ShouldBeInvalid((await _harness.PurgeEhrAsync(TenantA, ehrId, reason: (PurgeReason)reason)).Problem, InvalidReason);

        (await _harness.Store.GetAsync(TenantA, ehrId, CancellationToken.None)).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-uid")]
    [InlineData("8f1f6d3c4a2b4c5d9e6f708192a3b4c5")]
    [InlineData("{8f1f6d3c-4a2b-4c5d-9e6f-708192a3b4c5}")]
    [InlineData(" 8f1f6d3c-4a2b-4c5d-9e6f-708192a3b4c5")]
    [InlineData("8f1f6d3c-4a2b-4c5d-9e6f-708192a3b4c5::test-system::1")]
    public async Task GivenAVersionedObjectUidThatIsNotAHyphenatedUuid_WhenTheCompositionIsPurged_ThenInvalid(string uid)
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);

        ShouldBeInvalid((await _harness.PurgeCompositionAsync(TenantA, ehrId, uid)).Problem, InvalidUid);
    }

    [Fact]
    public async Task GivenEveryRequestErrorAtOnce_WhenTheCompositionIsPurged_ThenInvalidListsThemInOrder()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);

        ShouldBeInvalid((await _harness.PurgeCompositionAsync(TenantA, ehrId, "nope", " ", (PurgeReason)7)).Problem, InvalidUid, InvalidActor, InvalidReason);
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenEitherPurgeRuns_ThenEhrNotFound()
    {
        var unknown = Guid.NewGuid();

        (await _harness.PurgeEhrAsync(TenantA, unknown)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknown));
        (await _harness.PurgeCompositionAsync(TenantA, unknown, Guid.NewGuid().ToString("D"))).Problem
            .ShouldBe(new OpenEhrProblem.EhrNotFound(unknown));
    }

    [Fact]
    public async Task GivenAnEhrWithoutTheComposition_WhenTheCompositionIsPurged_ThenNotFoundWithAFixedText()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);
        Guid otherEhr = await _harness.CreateEhrAsync(TenantA);
        Guid elsewhere = await _harness.CreateCompositionAsync(TenantA, otherEhr);

        (await _harness.PurgeCompositionAsync(TenantA, ehrId, Guid.NewGuid().ToString("D"))).Problem
            .ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
        (await _harness.PurgeCompositionAsync(TenantA, ehrId, elsewhere.ToString("D"))).Problem
            .ShouldBe(new OpenEhrProblem.NotFound(NoComposition));
    }

    [Fact]
    public async Task GivenAPendingReceiptForTheTarget_WhenEitherPurgeRuns_ThenAlreadyExistsAndNothingIsPurged()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);
        SourceVersionKey committed = OpenEhrTestWrites.SourceVersion("obs-1", "1");
        Guid composition = await _harness.CreateCompositionAsync(TenantA, ehrId, committed);
        await _harness.Store.RecordFailureAsync(TenantA, OpenEhrTestWrites.SourceVersion("obs-1", "2"), "transient", 3, CancellationToken.None);

        (await _harness.PurgeEhrAsync(TenantA, ehrId)).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(Pending));
        (await _harness.PurgeCompositionAsync(TenantA, ehrId, composition.ToString("D"))).Problem
            .ShouldBe(new OpenEhrProblem.AlreadyExists(Pending));

        (await _harness.Store.GetVersionsAsync(TenantA, ehrId, composition, CancellationToken.None)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAPurgeOverTheConfiguredBound_WhenPurged_ThenAlreadyExistsAndNothingIsPurged()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);
        await _harness.CreateCompositionAsync(TenantA, ehrId);
        _harness.Options.MaxRowsPerPurge = 6;

        (await _harness.PurgeEhrAsync(TenantA, ehrId)).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(OverLimit));

        (await _harness.Store.GetAsync(TenantA, ehrId, CancellationToken.None)).ShouldNotBeNull();
        _harness.Options.MaxRowsPerPurge = 7;
        (await _harness.PurgeEhrAsync(TenantA, ehrId)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAnEhr_WhenItIsPurgedTwice_ThenPurgedWithTheCountsThenAlreadyPurgedAndTheEhrIsGone()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);
        await _harness.CreateCompositionAsync(TenantA, ehrId, OpenEhrTestWrites.SourceVersion("obs-1", "1"));

        PurgeView first = (await _harness.PurgeEhrAsync(TenantA, ehrId, "admin-9", PurgeReason.AdministrativeCorrection)).Value;
        PurgeView second = (await _harness.PurgeEhrAsync(TenantA, ehrId, "admin-10")).Value;

        first.ShouldBe(new PurgeView(
            false, _harness.Time.GetUtcNow(), new PurgeCounts(2, 2, 2, 0, 0, 1, 1, Ehrs: 1, DirectoryLinks: 0, SubjectLinks: 0)));
        second.ShouldBe(new PurgeView(true, _harness.Time.GetUtcNow(), null));
        (await _harness.Store.GetAsync(TenantA, ehrId, CancellationToken.None)).ShouldBeNull();
        PurgeTombstone tombstone = (await _harness.Store.GetTombstoneAsync(TenantA, PurgeTarget.Ehr(ehrId), CancellationToken.None)).ShouldNotBeNull();
        tombstone.Audit.ShouldBe(new PurgeAudit("admin-9", PurgeReason.AdministrativeCorrection));
    }

    [Fact]
    public async Task GivenAComposition_WhenItIsPurgedByItsUidInEitherCase_ThenOnlyItIsGoneAndARepeatIsAlreadyPurged()
    {
        Guid ehrId = await _harness.CreateEhrAsync(TenantA);
        Guid composition = await _harness.CreateCompositionAsync(TenantA, ehrId);
        Guid kept = await _harness.CreateCompositionAsync(TenantA, ehrId);

        PurgeView purged = (await _harness.PurgeCompositionAsync(TenantA, ehrId, composition.ToString("D").ToUpperInvariant())).Value;
        PurgeView again = (await _harness.PurgeCompositionAsync(TenantA, ehrId, composition.ToString("D"))).Value;

        purged.AlreadyPurged.ShouldBeFalse();
        purged.Counts.ShouldBe(new PurgeCounts(1, 1, 1, 0, 0, 0, 0, Ehrs: 0, DirectoryLinks: 0, SubjectLinks: 0));
        again.AlreadyPurged.ShouldBeTrue();
        again.Counts.ShouldBeNull();
        (await _harness.Store.GetVersionsAsync(TenantA, ehrId, composition, CancellationToken.None)).ShouldBeEmpty();
        (await _harness.Store.GetVersionsAsync(TenantA, ehrId, kept, CancellationToken.None)).Count.ShouldBe(1);
        (await _harness.Store.GetAsync(TenantA, ehrId, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTheSameEhrIdInTwoTenants_WhenPurgedInOne_ThenTheOtherTenantsEhrStays()
    {
        var ehrId = Guid.NewGuid();
        await _harness.CreateEhrAsync(TenantA, ehrId);
        await _harness.CreateEhrAsync(PurgeHarness.TenantB, ehrId);

        (await _harness.PurgeEhrAsync(TenantA, ehrId)).IsSuccess.ShouldBeTrue();

        (await _harness.Store.GetAsync(PurgeHarness.TenantB, ehrId, CancellationToken.None)).ShouldNotBeNull();
        (await _harness.PurgeEhrAsync(PurgeHarness.TenantB, ehrId)).Value.AlreadyPurged.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenNullCommands_WhenHandled_ThenTheyThrow()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _harness.PurgeEhr.HandleAsync(null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => _harness.PurgeComposition.HandleAsync(null!, CancellationToken.None));
    }

    [Fact]
    public void GivenNullDependencies_WhenHandlersAreBuilt_ThenTheyThrow()
    {
        var store = new InMemoryOpenEhrStore();
        var options = new PhysicalDeleteOptions();
        Should.Throw<ArgumentNullException>(() => new PurgeEhrHandler(null!, _harness.Digester, options));
        Should.Throw<ArgumentNullException>(() => new PurgeEhrHandler(store, null!, options));
        Should.Throw<ArgumentNullException>(() => new PurgeEhrHandler(store, _harness.Digester, null!));
        Should.Throw<ArgumentNullException>(() => new PurgeCompositionHandler(null!, _harness.Digester, options));
        Should.Throw<ArgumentNullException>(() => new PurgeCompositionHandler(store, null!, options));
        Should.Throw<ArgumentNullException>(() => new PurgeCompositionHandler(store, _harness.Digester, null!));
    }

    private static void ShouldBeInvalid(OpenEhrProblem problem, params string[] errors) =>
        problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(errors);
}
