// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Text;
using System.Xml;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

public sealed class TemplateCatalogTests
{
    private const string MinimalEvaluation = "valid_templates/minimal/minimal_evaluation.opt";
    private const string MinimalEvaluationId = "minimal_evaluation.en.v1";
    private const string Marker = "Zq7Secret";

    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenTemplateProvisionedInTenantA_WhenTenantsLookItUp_ThenOnlyTenantAFindsIt()
    {
        await UploadAsync(MinimalEvaluation);

        OperationalTemplate? inA = await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);
        OperationalTemplate? inB = await _app.Templates.GetAsync(ApplicationHarness.TenantB, MinimalEvaluationId, CancellationToken.None);

        inA.ShouldNotBeNull().TemplateId.ShouldBe(MinimalEvaluationId);
        inB.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTenantAUsedTheTemplateFirst_WhenTenantBLooksItUp_ThenTenantBStillDoesNotFindIt()
    {
        await UploadAsync(MinimalEvaluation);
        (await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None)).ShouldNotBeNull();

        (await _app.Templates.GetAsync(ApplicationHarness.TenantB, MinimalEvaluationId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTemplateLookedUpBeforeItWasProvisioned_WhenLookingItUpAgainAfterUpload_ThenItIsFound()
    {
        (await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None)).ShouldBeNull();
        await UploadAsync(MinimalEvaluation);

        OperationalTemplate? found = await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);

        found.ShouldNotBeNull().Definition.ArchetypeId.ShouldBe("openEHR-EHR-COMPOSITION.minimal.v1");
    }

    [Fact]
    public async Task GivenTemplateIdDifferingOnlyInTrailingWhitespace_WhenLookingItUp_ThenItIsNotFound()
    {
        await UploadAsync(MinimalEvaluation);

        (await _app.Templates.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId + " ", CancellationToken.None)).ShouldBeNull();
    }

    // The stored text is decoded, so its declared encoding is ignored when the catalog parses it, as when it was uploaded.
    // Upload hands its own parse to the harness's catalog, so a fresh catalog is used: it reads the stored text and
    // parses it cold.
    [Fact]
    public async Task GivenTemplateDeclaringUtf16_WhenLookingItUp_ThenItIsParsedFromTheStoredText()
    {
        string xml = OptText.ReplaceFirst(
            CnfFixtures.TemplateXml(MinimalEvaluation), "encoding=\"utf-8\"", "encoding=\"UTF-16\"");
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(ApplicationHarness.TenantA, xml), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store, _app.Options);

        OperationalTemplate? found = await catalog.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);

        found.ShouldNotBeNull().Concept.ShouldBe("Minimal evaluation");
        store.Reads.ShouldBe([(ApplicationHarness.TenantA, MinimalEvaluationId)]);
    }

    // The lookups start together and all wait on the one store read, held open until every one has begun.
    [Fact]
    public async Task GivenConcurrentColdLookupsOfOneTemplate_WhenTheStoreReadCompletes_ThenTheStoreIsReadOnceAndEveryLookupGetsTheSameTemplate()
    {
        const int lookups = 16;
        var store = new CountingTemplateStore(_app.Store);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate = release.Task;
        var catalog = new TemplateCatalog(store, _app.Options);
        using var start = new ManualResetEventSlim();
        Task<Task<OperationalTemplate?>>[] begun = [.. Enumerable.Range(0, lookups).Select(_ => Task.Factory.StartNew(
            () =>
            {
                start.Wait();
                return catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None);
            },
            CancellationToken.None,
            TaskCreationOptions.DenyChildAttach,
            TaskScheduler.Default))];
        start.Set();
        Task<OperationalTemplate?>[] pending = await Task.WhenAll(begun);

        release.SetResult();
        OperationalTemplate?[] found = await Task.WhenAll(pending);

        store.Reads.Count.ShouldBe(1);
        OperationalTemplate template = found[0].ShouldNotBeNull();
        found.ShouldAllBe(each => ReferenceEquals(each, template));
    }

    // A failed read is not cached: the next lookup reads the store again.
    [Fact]
    public async Task GivenStoreReadThatFailed_WhenLookingTheTemplateUpAgain_ThenTheStoreIsReadAgainAndTheTemplateIsFound()
    {
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store, _app.Options);
        store.FailNextRead(new InvalidOperationException("The template store is unavailable."));
        await Should.ThrowAsync<InvalidOperationException>(
            () => catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None));

        OperationalTemplate? found = await catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None);

        found.ShouldNotBeNull().TemplateId.ShouldBe(OpenEhrTestRm.TemplateId);
        store.Reads.Count.ShouldBe(2);
    }

    // The canceled lookup is the one that began the read; its cancellation ends its own wait, not the read.
    [Fact]
    public async Task GivenTwoLookupsWaitingOnOneRead_WhenTheFirstIsCanceled_ThenTheOtherGetsTheTemplateFromThatRead()
    {
        var store = new CountingTemplateStore(_app.Store);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate = release.Task;
        var catalog = new TemplateCatalog(store, _app.Options);
        using var cancellation = new CancellationTokenSource();
        Task<OperationalTemplate?> canceled = catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, cancellation.Token);
        Task<OperationalTemplate?> waiting = catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None);

        await cancellation.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => canceled);
        waiting.IsCompleted.ShouldBeFalse();
        release.SetResult();

        OperationalTemplate template = (await waiting).ShouldNotBeNull();
        (await catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None)).ShouldBeSameAs(template);
        store.Reads.Count.ShouldBe(1);
    }

    // The store read completes synchronously and holds its thread, as a slow synchronous read or a slow parse would. The
    // lookup that began the load and a later one are each canceled while it is held, and each ends without waiting for
    // it; the load goes on and the lookup still waiting gets its template. Guard only bounds a failure; nothing is timed.
    [Fact]
    public async Task GivenStoreReadBlockingSynchronously_WhenLookupsWaitingOnItAreCanceled_ThenEachEndsWhileItIsBlockedAndAnotherGetsTheTemplate()
    {
        TimeSpan guard = TimeSpan.FromSeconds(30);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var store = new SynchronouslyBlockingTemplateStore(_app.Store, entered, release);
        var catalog = new TemplateCatalog(store, _app.Options);
        using var firstCancellation = new CancellationTokenSource();
        using var secondCancellation = new CancellationTokenSource();
        Task<OperationalTemplate?> first = Task.Run(
            () => catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, firstCancellation.Token));
        try
        {
            (await Task.Run(() => entered.Wait(guard))).ShouldBeTrue();

            await firstCancellation.CancelAsync();
            await Should.ThrowAsync<OperationCanceledException>(() => first.WaitAsync(guard));
            Task<OperationalTemplate?> second = catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, secondCancellation.Token);
            Task<OperationalTemplate?> waiting = catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None);
            second.IsCompleted.ShouldBeFalse();
            await secondCancellation.CancelAsync();
            await Should.ThrowAsync<OperationCanceledException>(() => second.WaitAsync(guard));
            waiting.IsCompleted.ShouldBeFalse();
            release.Set();

            (await waiting.WaitAsync(guard)).ShouldNotBeNull().TemplateId.ShouldBe(OpenEhrTestRm.TemplateId);
            store.Reads.Count.ShouldBe(1);
        }
        finally
        {
            // A failed run must not leave the read's thread held.
            release.Set();
        }
    }

    // Upload parsed the text it stored, so the catalog is handed that parse: nothing reads the store afterwards.
    [Fact]
    public async Task GivenTemplateUploaded_WhenLookingItUp_ThenTheCatalogDoesNotReadTheStore()
    {
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store, _app.Options);
        var upload = new UploadTemplateHandler(store, _app.Store, _app.Time, catalog, _app.Options, _app.UploadOptions);
        await UploadAsync(upload, ApplicationHarness.TenantA, MinimalEvaluation);

        OperationalTemplate? found = await catalog.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);

        found.ShouldNotBeNull().Concept.ShouldBe("Minimal evaluation");
        (await catalog.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None)).ShouldBeSameAs(found);
        store.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTemplateUploadedInTenantA_WhenTenantBLooksItUp_ThenTenantBReadsItsOwnStoreAndFindsNothing()
    {
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store, _app.Options);
        var upload = new UploadTemplateHandler(store, _app.Store, _app.Time, catalog, _app.Options, _app.UploadOptions);
        await UploadAsync(upload, ApplicationHarness.TenantA, MinimalEvaluation);

        OperationalTemplate? inB = await catalog.GetAsync(ApplicationHarness.TenantB, MinimalEvaluationId, CancellationToken.None);

        inB.ShouldBeNull();
        store.Reads.ShouldBe([(ApplicationHarness.TenantB, MinimalEvaluationId)]);
    }

    // The id is taken, so the stored text, not the rejected upload's, is what a lookup must answer.
    [Fact]
    public async Task GivenTemplateIdAlreadyStoredWithOtherTextAndTheRejectPolicy_WhenUploadIsRejectedAsAlreadyExisting_ThenTheCatalogAnswersFromTheStoredText()
    {
        _app.UploadOptions.Reupload = TemplateReuploadPolicy.Reject;
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store, _app.Options);
        await UploadAsync(_app.UploadTemplate, ApplicationHarness.TenantA, MinimalEvaluation);
        string other = OptText.ReplaceFirst(
            CnfFixtures.TemplateXml(MinimalEvaluation), "<concept>Minimal evaluation</concept>", "<concept>Other concept</concept>");
        var upload = new UploadTemplateHandler(store, _app.Store, _app.Time, catalog, _app.Options, _app.UploadOptions);

        OpenEhrResult<TemplateView> result = await upload.HandleAsync(
            new UploadTemplateCommand(ApplicationHarness.TenantA, other), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
        OperationalTemplate? found = await catalog.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);
        found.ShouldNotBeNull().Concept.ShouldBe("Minimal evaluation");
        store.Reads.Count.ShouldBe(1);
    }

    // The catalog reads an empty store, so its held read stands for one made before the upload stored the template. The
    // upload, returning, hands its parse over; a lookup made after it neither waits for that read nor loses the template
    // when the read, answering unknown, ends.
    [Fact]
    public async Task GivenColdLookupStillReadingWhenTheTemplateIsUploaded_WhenLookingItUpAfterTheUpload_ThenTheUploadedTemplateIsFoundAtOnceAndKept()
    {
        var store = new CountingTemplateStore(new InMemoryOpenEhrStore());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate = release.Task;
        var catalog = new TemplateCatalog(store, _app.Options);
        var upload = new UploadTemplateHandler(_app.Store, _app.Store, _app.Time, catalog, _app.Options, _app.UploadOptions);
        Task<OperationalTemplate?> cold = catalog.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);
        await UploadAsync(upload, ApplicationHarness.TenantA, MinimalEvaluation);

        Task<OperationalTemplate?> afterUpload = catalog.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None);

        afterUpload.IsCompletedSuccessfully.ShouldBeTrue();
        OperationalTemplate uploaded = (await afterUpload).ShouldNotBeNull();
        uploaded.Concept.ShouldBe("Minimal evaluation");
        cold.IsCompleted.ShouldBeFalse();
        release.SetResult();
        (await cold).ShouldBeNull();
        (await catalog.GetAsync(ApplicationHarness.TenantA, MinimalEvaluationId, CancellationToken.None)).ShouldBeSameAs(uploaded);
        store.Reads.Count.ShouldBe(1);
    }

    // A change's publication replaces whatever entry the key has, a loaded one included: the change stored its text after
    // that load read the store, and no eviction since it began says a newer change came after it.
    [Fact]
    public async Task GivenTemplateLoadedFromTheStore_WhenAChangePublishesAnotherParseOfIt_ThenLookupsAnswerThePublishedParse()
    {
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store, _app.Options);
        OperationalTemplate loaded = (await catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None))
            .ShouldNotBeNull();
        CatalogTemplate other = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        other.Template.ShouldNotBeSameAs(loaded);

        catalog.Warm(ApplicationHarness.TenantA, other, catalog.BeginChange());

        (await catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None)).ShouldBeSameAs(other.Template);
        store.Reads.Count.ShouldBe(1);
    }

    // Text upload would reject, put in the store directly: a lookup fails with the typed exception, which names only where
    // the parse failed (as the parse itself reports it), and the failed load is not cached.
    [Theory]
    [InlineData("not well-formed")]
    [InlineData("not an OPT")]
    [InlineData("unpaired surrogate")]
    public async Task GivenStoredTextThatDoesNotParse_WhenLookingItUp_ThenStoredTemplateUnparseableWithOnlyThePositionAndTheNextLookupLoadsAgain(string defect)
    {
        const string templateId = "ignixa_unparseable.en.v1";
        string xml = defect switch
        {
            "not well-formed" => $"<template xmlns=\"http://schemas.openehr.org/v1\">\n  <concept>{Marker}</concpt>",
            "not an OPT" => OptText.ReplaceFirst(CnfFixtures.TemplateXml(MinimalEvaluation), "</concept>", $"</concept>\n<{Marker}/>"),
            _ => $"<template xmlns=\"http://schemas.openehr.org/v1\"><concept>{Marker}{(char)0xD800}</concept></template>",
        };
        (int line, int position) = ParseFailurePosition(xml);
        (line > 0 && position > 0).ShouldBe(defect != "unpaired surrogate");
        (await _app.Store.AddAsync(
            ApplicationHarness.TenantA,
            new TemplateRecord(templateId, xml, Marker, "openEHR-EHR-COMPOSITION.minimal.v1", _app.Time.Now),
            CancellationToken.None)).ShouldBeTrue();
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store, _app.Options);

        StoredTemplateUnparseableException failure = await Should.ThrowAsync<StoredTemplateUnparseableException>(
            () => catalog.GetAsync(ApplicationHarness.TenantA, templateId, CancellationToken.None));

        (failure.LineNumber, failure.LinePosition).ShouldBe((line, position));
        failure.TemplateId.ShouldBe(templateId);
        failure.Message.ShouldBe(StoredTemplateUnparseableException.FixedMessage);
        failure.Data.Count.ShouldBe(0);
        failure.InnerException.ShouldBeNull();
        failure.ToString().ShouldNotContain(Marker);
        failure.ToString().ShouldNotContain(templateId);
        await Should.ThrowAsync<StoredTemplateUnparseableException>(
            () => catalog.GetAsync(ApplicationHarness.TenantA, templateId, CancellationToken.None));
        store.Reads.Count.ShouldBe(2);
    }

    // A template upload once accepted can stop parsing when the parser's bounds tighten: here a node id past the 256
    // character identifier limit. The failure names the template, for the server's log, so an operator can find it; the
    // message and the text of the exception still do not.
    [Fact]
    public async Task GivenAStoredTemplateWithAnIdentifierOverTheParsersLimit_WhenLookingItUp_ThenStoredTemplateUnparseableCarriesItsIdForTheLogOnly()
    {
        const string templateId = "ignixa_long_node_id.en.v1";
        string xml = OptText.ReplaceFirst(CnfFixtures.TemplateXml(MinimalEvaluation), "<node_id>at0000</node_id>", $"<node_id>{new string('x', 257)}</node_id>");
        (await _app.Store.AddAsync(
            ApplicationHarness.TenantA,
            new TemplateRecord(templateId, xml, Marker, "openEHR-EHR-COMPOSITION.minimal.v1", _app.Time.Now),
            CancellationToken.None)).ShouldBeTrue();
        var catalog = new TemplateCatalog(_app.Store, _app.Options);

        StoredTemplateUnparseableException failure = await Should.ThrowAsync<StoredTemplateUnparseableException>(
            () => catalog.GetAsync(ApplicationHarness.TenantA, templateId, CancellationToken.None));

        failure.TemplateId.ShouldBe(templateId);
        failure.LineNumber.ShouldBeGreaterThan(0);
        failure.Message.ShouldBe(StoredTemplateUnparseableException.FixedMessage);
        failure.Data.Count.ShouldBe(0);
        failure.ToString().ShouldNotContain(templateId);
    }

    // Each tenant has the test template, so each tenant's lookup is its own entry. Only the last three loaded are held:
    // looking them up reads nothing, and the first two are read again.
    [Fact]
    public async Task GivenBoundOfThree_WhenFiveTemplatesHaveBeenLoaded_ThenOnlyTheLastThreeAreAnsweredWithoutReadingTheStore()
    {
        CountingTemplateStore store = await TemplateInTenantsAsync(5);
        TemplateCatalog catalog = BoundedCatalog(store, 3);
        for (int tenant = 1; tenant <= 5; tenant++)
        {
            (await LookUpAsync(catalog, tenant)).ShouldNotBeNull();
        }

        foreach (int tenant in (int[])[5, 4, 3])
        {
            (await LookUpAsync(catalog, tenant)).ShouldNotBeNull();
        }

        store.Reads.Count.ShouldBe(5);
        (await LookUpAsync(catalog, 1)).ShouldNotBeNull();
        (await LookUpAsync(catalog, 2)).ShouldNotBeNull();
        store.ReadsIn(new TenantId(1)).ShouldBe(2);
        store.ReadsIn(new TenantId(2)).ShouldBe(2);
        store.Reads.Count.ShouldBe(7);
    }

    // The first template, looked up again, is more recently used than the second, so the third evicts the second. The
    // evicted template's next lookup reads the store and parses it again.
    [Fact]
    public async Task GivenBoundOfTwoAndTheFirstTemplateLookedUpAgain_WhenAThirdIsLoaded_ThenTheLeastRecentlyUsedIsEvictedAndReloadedFromTheStore()
    {
        CountingTemplateStore store = await TemplateInTenantsAsync(3);
        TemplateCatalog catalog = BoundedCatalog(store, 2);
        OperationalTemplate first = (await LookUpAsync(catalog, 1)).ShouldNotBeNull();
        OperationalTemplate second = (await LookUpAsync(catalog, 2)).ShouldNotBeNull();
        (await LookUpAsync(catalog, 1)).ShouldBeSameAs(first);

        (await LookUpAsync(catalog, 3)).ShouldNotBeNull();

        (await LookUpAsync(catalog, 1)).ShouldBeSameAs(first);
        store.ReadsIn(new TenantId(1)).ShouldBe(1);
        OperationalTemplate reloaded = (await LookUpAsync(catalog, 2)).ShouldNotBeNull();
        reloaded.ShouldNotBeSameAs(second);
        reloaded.TemplateId.ShouldBe(OpenEhrTestRm.TemplateId);
        store.ReadsIn(new TenantId(2)).ShouldBe(2);
    }

    // The first tenant's read is held while two others load, either of which would evict the first's entry were it held:
    // a second lookup of the first still joins its one load. Released, the load completes, is answered from the catalog,
    // and, held now as the most recently used, evicts the template loaded last.
    [Fact]
    public async Task GivenALoadStillReadingWhenTheBoundIsFilled_WhenItsReadCompletes_ThenItWasNeverEvictedAndIsHeld()
    {
        CountingTemplateStore store = await TemplateInTenantsAsync(3);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.HoldReads(new TenantId(1), release.Task);
        TemplateCatalog catalog = BoundedCatalog(store, 1);
        Task<OperationalTemplate?> held = LookUpAsync(catalog, 1);
        (await LookUpAsync(catalog, 2)).ShouldNotBeNull();
        (await LookUpAsync(catalog, 3)).ShouldNotBeNull();

        Task<OperationalTemplate?> joined = LookUpAsync(catalog, 1);
        held.IsCompleted.ShouldBeFalse();
        joined.IsCompleted.ShouldBeFalse();
        release.SetResult();

        OperationalTemplate template = (await held).ShouldNotBeNull();
        (await joined).ShouldBeSameAs(template);
        (await LookUpAsync(catalog, 1)).ShouldBeSameAs(template);
        store.ReadsIn(new TenantId(1)).ShouldBe(1);
        (await LookUpAsync(catalog, 3)).ShouldNotBeNull();
        store.ReadsIn(new TenantId(3)).ShouldBe(2);
    }

    // At a bound of one, the first tenant's cold read is held while upload warms its template, which replaces the load's
    // entry. Released, the read succeeds, but its load, displaced, gives only its own waiters the template: the warmed
    // entry stays the one held. Warming the second tenant's template then evicts it, the only entry held, and nothing of
    // the first tenant's stays resident beyond the bound: its next lookup reads the store and parses again.
    [Fact]
    public async Task GivenBoundOfOneAndALoadDisplacedByAWarmThatSucceeds_WhenAnotherTemplateIsWarmed_ThenTheFirstIsReadFromTheStoreAgain()
    {
        CountingTemplateStore store = await TemplateInTenantsAsync(2);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.HoldReads(new TenantId(1), release.Task);
        TemplateCatalog catalog = BoundedCatalog(store, 1);
        CatalogTemplate warmedFirst = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        Task<OperationalTemplate?> held = LookUpAsync(catalog, 1);
        catalog.Warm(new TenantId(1), warmedFirst, catalog.BeginChange());
        release.SetResult();
        OperationalTemplate loaded = (await held).ShouldNotBeNull();
        loaded.ShouldNotBeSameAs(warmedFirst.Template);
        (await LookUpAsync(catalog, 1)).ShouldBeSameAs(warmedFirst.Template);
        store.ReadsIn(new TenantId(1)).ShouldBe(1);

        catalog.Warm(new TenantId(2), CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml()), catalog.BeginChange());

        OperationalTemplate reloaded = (await LookUpAsync(catalog, 1)).ShouldNotBeNull();
        store.ReadsIn(new TenantId(1)).ShouldBe(2);
        reloaded.ShouldNotBeSameAs(warmedFirst.Template);
        reloaded.ShouldNotBeSameAs(loaded);
        reloaded.TemplateId.ShouldBe(OpenEhrTestRm.TemplateId);
    }

    // A load gives its waiters its template and is held in one step, under the catalog's lock, and its waiters resume
    // only after, off the load's thread. The lookup is made with no synchronization context, so nothing but that keeps
    // its continuation, run as it returns, off the lock: there another thread warms a second tenant's template, which
    // takes the lock, and is not held up by the load. The lookup is waiting on the held read when the read is released.
    // The load's entry was held when its waiter resumed, so at a bound of one that warm evicts it. Guard only bounds a
    // failure; nothing is timed.
    [Fact]
    public async Task GivenLookupWaitingOnALoad_WhenItsContinuationWarmsAnotherTemplateAsTheLoadCompletes_ThenTheWarmIsNotHeldUpAndEvictsTheLoadedTemplate()
    {
        TimeSpan guard = TimeSpan.FromSeconds(10);
        CountingTemplateStore store = await TemplateInTenantsAsync(1);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate = release.Task;
        TemplateCatalog catalog = BoundedCatalog(store, 1);
        CatalogTemplate warmed = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        Task<OperationalTemplate?> lookup = WithoutSynchronizationContext(() => LookUpAsync(catalog, 1));
        lookup.IsCompleted.ShouldBeFalse();
        Task<bool> warmedAsItReturned = lookup.ContinueWith(
            _ => Task.Run(() => catalog.Warm(new TenantId(2), warmed, catalog.BeginChange())).Wait(guard),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        release.SetResult();

        (await warmedAsItReturned).ShouldBeTrue();
        OperationalTemplate loaded = (await lookup).ShouldNotBeNull();
        store.Gate = null;
        (await LookUpAsync(catalog, 2)).ShouldBeSameAs(warmed.Template);
        (await LookUpAsync(catalog, 1)).ShouldNotBeSameAs(loaded);
        store.ReadsIn(new TenantId(1)).ShouldBe(2);
        store.ReadsIn(new TenantId(2)).ShouldBe(0);
    }

    // A load completes under the catalog's lock, on the load's thread. A lookup awaiting under a synchronization context
    // must not have the context posted to by that thread then: the post would run under the lock, and a context's post
    // may itself need a lock held by a thread entering the catalog. The read completes synchronously and holds the load's
    // thread, so the lookup is waiting on the load when the read is released, and the load completes on the reading
    // thread; a post made by that thread is made from within the load's completion. Guard only bounds a failure.
    [Fact]
    public async Task GivenLookupAwaitingUnderASynchronizationContext_WhenItsLoadCompletes_ThenTheLoadsThreadPostsNothingToTheContext()
    {
        TimeSpan guard = TimeSpan.FromSeconds(30);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var store = new SynchronouslyBlockingTemplateStore(_app.Store, entered, release);
        var catalog = new TemplateCatalog(store, _app.Options);
        var context = new PostRecordingSynchronizationContext();
        try
        {
            Task<OperationalTemplate?> lookup = context.Run(
                () => catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None));
            (await Task.Run(() => entered.Wait(guard))).ShouldBeTrue();
            lookup.IsCompleted.ShouldBeFalse();

            release.Set();

            (await lookup.WaitAsync(guard)).ShouldNotBeNull().TemplateId.ShouldBe(OpenEhrTestRm.TemplateId);
            context.PostingThreads.ShouldNotContain(store.ReadingThreads.Single());
        }
        finally
        {
            // A failed run must not leave the read's thread held.
            release.Set();
        }
    }

    // As above, but the caller itself awaits the lookup under the context, with a token that cannot be canceled, so the
    // context is posted to at least once: the caller's own continuation. A lookup that handed the caller the load's
    // shared task, or awaited it on the caller's context, would have the load's thread post while it completes the load,
    // under the catalog's lock. Each post therefore probes the lock: it warms another tenant's template from another
    // thread, which takes the lock, and records whether that warm got through. Guard only bounds a failure.
    [Fact]
    public async Task GivenCallerAwaitingTheLookupUnderASynchronizationContext_WhenItsLoadCompletes_ThenEveryPostIsMadeWithTheCatalogUnlocked()
    {
        TimeSpan guard = TimeSpan.FromSeconds(10);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var store = new SynchronouslyBlockingTemplateStore(_app.Store, entered, release);
        var catalog = new TemplateCatalog(store, _app.Options);
        CatalogTemplate warmed = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        var warmsGotThrough = new ConcurrentQueue<bool>();
        var context = new PostRecordingSynchronizationContext(() =>
        {
            // A thread of its own: a task waited on could be run inline on the posting thread, which may hold the lock.
            var warm = new Thread(() => catalog.Warm(ApplicationHarness.TenantB, warmed, catalog.BeginChange()));
            warm.Start();
            warmsGotThrough.Enqueue(warm.Join(guard));
        });
        try
        {
            Task<OperationalTemplate?> lookup = context.Run(
                async () => await catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None));
            (await Task.Run(() => entered.Wait(guard))).ShouldBeTrue();
            lookup.IsCompleted.ShouldBeFalse();

            release.Set();

            (await lookup.WaitAsync(4 * guard)).ShouldNotBeNull().TemplateId.ShouldBe(OpenEhrTestRm.TemplateId);
            warmsGotThrough.ShouldNotBeEmpty();
            warmsGotThrough.ShouldAllBe(gotThrough => gotThrough);
        }
        finally
        {
            // A failed run must not leave the read's thread held.
            release.Set();
        }
    }

    // A warmed template is held like a loaded one: warming one more than the bound evicts the least recently used.
    [Fact]
    public async Task GivenBoundOfTwoFilledByLoads_WhenATemplateIsWarmed_ThenTheLeastRecentlyUsedIsEvicted()
    {
        CountingTemplateStore store = await TemplateInTenantsAsync(3);
        TemplateCatalog catalog = BoundedCatalog(store, 2);
        (await LookUpAsync(catalog, 1)).ShouldNotBeNull();
        OperationalTemplate second = (await LookUpAsync(catalog, 2)).ShouldNotBeNull();
        CatalogTemplate warmed = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());

        catalog.Warm(new TenantId(3), warmed, catalog.BeginChange());

        (await LookUpAsync(catalog, 3)).ShouldBeSameAs(warmed.Template);
        (await LookUpAsync(catalog, 2)).ShouldBeSameAs(second);
        store.Reads.Count.ShouldBe(2);
        (await LookUpAsync(catalog, 1)).ShouldNotBeNull();
        store.ReadsIn(new TenantId(1)).ShouldBe(2);
    }

    // Publishing a key that holds a loaded template replaces it with the published one, the most recently used, so the
    // next load evicts the other.
    [Fact]
    public async Task GivenBoundOfTwoFilledByLoads_WhenTheLeastRecentlyUsedIsWarmedAndAThirdIsLoaded_ThenTheOtherIsEvicted()
    {
        CountingTemplateStore store = await TemplateInTenantsAsync(3);
        TemplateCatalog catalog = BoundedCatalog(store, 2);
        (await LookUpAsync(catalog, 1)).ShouldNotBeNull();
        (await LookUpAsync(catalog, 2)).ShouldNotBeNull();
        CatalogTemplate published = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        catalog.Warm(new TenantId(1), published, catalog.BeginChange());

        (await LookUpAsync(catalog, 3)).ShouldNotBeNull();

        (await LookUpAsync(catalog, 1)).ShouldBeSameAs(published.Template);
        store.ReadsIn(new TenantId(1)).ShouldBe(1);
        (await LookUpAsync(catalog, 2)).ShouldNotBeNull();
        store.ReadsIn(new TenantId(2)).ShouldBe(2);
    }

    // A lookup that finds a warmed template uses it, as it does a loaded one: the first warmed, looked up after the
    // second is warmed, is more recently used than the second, so a third, loaded, evicts the second.
    [Fact]
    public async Task GivenBoundOfTwoFilledByWarmsAndTheFirstLookedUp_WhenAThirdIsLoaded_ThenTheOtherIsEvicted()
    {
        CountingTemplateStore store = await TemplateInTenantsAsync(3);
        TemplateCatalog catalog = BoundedCatalog(store, 2);
        CatalogTemplate first = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        CatalogTemplate second = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        catalog.Warm(new TenantId(1), first, catalog.BeginChange());
        catalog.Warm(new TenantId(2), second, catalog.BeginChange());
        (await LookUpAsync(catalog, 1)).ShouldBeSameAs(first.Template);

        (await LookUpAsync(catalog, 3)).ShouldNotBeNull();

        (await LookUpAsync(catalog, 1)).ShouldBeSameAs(first.Template);
        store.ReadsIn(new TenantId(1)).ShouldBe(0);
        (await LookUpAsync(catalog, 2)).ShouldNotBeSameAs(second.Template);
        store.ReadsIn(new TenantId(2)).ShouldBe(1);
    }

    // Lookups and warms of twice as many templates as the bound race on the thread pool. Whatever the interleaving, each
    // lookup gets its template, and afterwards exactly the bound's number are held: every template was loaded or warmed,
    // so the bound was filled, and only eviction past it removes a held entry. Each tenant is then looked up once more
    // with every store read held, so no lookup that misses can load (and evict) until all have been made: a hit is
    // answered at once, and the hits are counted before any miss changes what is held.
    [Fact]
    public async Task GivenConcurrentLookupsAndWarmsOfMoreTemplatesThanTheBound_WhenTheyAllEnd_ThenEachGotItsTemplateAndTheBoundHolds()
    {
        const int bound = 4;
        const int tenants = 2 * bound;
        CountingTemplateStore store = await TemplateInTenantsAsync(tenants);
        TemplateCatalog catalog = BoundedCatalog(store, bound);
        CatalogTemplate warmed = CatalogTemplate.Parse(OpenEhrTestRm.TemplateOptXml());
        using var start = new ManualResetEventSlim();
        Task<OperationalTemplate?>[] work = [.. Enumerable.Range(0, 32 * tenants).Select(i => Task.Run(async () =>
        {
            start.Wait();
            int tenant = (i % tenants) + 1;
            if (i % 5 == 0)
            {
                catalog.Warm(new TenantId(tenant), warmed, catalog.BeginChange());
            }

            return await LookUpAsync(catalog, tenant);
        }))];
        start.Set();

        OperationalTemplate?[] found = await Task.WhenAll(work);

        found.ShouldAllBe(template => template != null && template.TemplateId == OpenEhrTestRm.TemplateId);
        int readsBefore = store.Reads.Count;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate = release.Task;
        var probes = new List<Task<OperationalTemplate?>>(tenants);
        try
        {
            for (int tenant = 1; tenant <= tenants; tenant++)
            {
                probes.Add(LookUpAsync(catalog, tenant));
            }

            probes.Count(probe => probe.IsCompletedSuccessfully).ShouldBe(bound);
        }
        finally
        {
            release.SetResult();
        }

        (await Task.WhenAll(probes)).ShouldAllBe(template => template != null);
        (store.Reads.Count - readsBefore).ShouldBe(tenants - bound);
    }

    private static TemplateCatalog BoundedCatalog(CountingTemplateStore store, int maxEntries) =>
        new(store, new OpenEhrApplicationOptions { TemplateCatalogMaxEntries = maxEntries });

    private static Task<OperationalTemplate?> LookUpAsync(TemplateCatalog catalog, int tenant) =>
        catalog.GetAsync(new TenantId(tenant), OpenEhrTestRm.TemplateId, CancellationToken.None);

    // Runs action on the calling thread with no synchronization context current (the test runner's own is restored after).
    private static T WithoutSynchronizationContext<T>(Func<T> action)
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            return action();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    // A store in which tenants 1 to count each have the test template.
    private async Task<CountingTemplateStore> TemplateInTenantsAsync(int count)
    {
        var inner = new InMemoryOpenEhrStore();
        string xml = OpenEhrTestRm.TemplateOptXml();
        for (int tenant = 1; tenant <= count; tenant++)
        {
            (await inner.AddAsync(
                new TenantId(tenant),
                new TemplateRecord(OpenEhrTestRm.TemplateId, xml, "Test template", "openEHR-EHR-COMPOSITION.minimal.v1", _app.Time.Now),
                CancellationToken.None)).ShouldBeTrue();
        }

        return new CountingTemplateStore(inner);
    }

    private async Task UploadAsync(string name) => await UploadAsync(_app.UploadTemplate, ApplicationHarness.TenantA, name);

    private static async Task UploadAsync(UploadTemplateHandler upload, TenantId tenantId, string name)
    {
        OpenEhrResult<TemplateView> result = await upload.HandleAsync(
            new UploadTemplateCommand(tenantId, CnfFixtures.TemplateXml(name)), CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
    }

    // Where the parse of xml fails, as the failure reports it; (0, 0) for an unpaired surrogate, which has no position.
    private static (int Line, int Position) ParseFailurePosition(string xml)
    {
        try
        {
            _ = TemplateCatalog.Parse(xml);
        }
        catch (XmlException ex)
        {
            return (ex.LineNumber, ex.LinePosition);
        }
        catch (OperationalTemplateParseException ex)
        {
            return (ex.LineNumber, ex.LinePosition);
        }
        catch (EncoderFallbackException)
        {
            return (0, 0);
        }

        throw new ShouldAssertException("The text parsed.");
    }
}
