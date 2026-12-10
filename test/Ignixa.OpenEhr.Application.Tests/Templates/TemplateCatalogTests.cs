// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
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
        var catalog = new TemplateCatalog(store);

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
        var catalog = new TemplateCatalog(store);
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
        var catalog = new TemplateCatalog(store);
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
        var catalog = new TemplateCatalog(store);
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
        var catalog = new TemplateCatalog(store);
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
        var catalog = new TemplateCatalog(store);
        var upload = new UploadTemplateHandler(store, _app.Time, catalog);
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
        var catalog = new TemplateCatalog(store);
        var upload = new UploadTemplateHandler(store, _app.Time, catalog);
        await UploadAsync(upload, ApplicationHarness.TenantA, MinimalEvaluation);

        OperationalTemplate? inB = await catalog.GetAsync(ApplicationHarness.TenantB, MinimalEvaluationId, CancellationToken.None);

        inB.ShouldBeNull();
        store.Reads.ShouldBe([(ApplicationHarness.TenantB, MinimalEvaluationId)]);
    }

    // The id is taken, so the stored text, not the rejected upload's, is what a lookup must answer.
    [Fact]
    public async Task GivenTemplateIdAlreadyStoredWithOtherText_WhenUploadIsRejectedAsAlreadyExisting_ThenTheCatalogAnswersFromTheStoredText()
    {
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store);
        await UploadAsync(_app.UploadTemplate, ApplicationHarness.TenantA, MinimalEvaluation);
        string other = OptText.ReplaceFirst(
            CnfFixtures.TemplateXml(MinimalEvaluation), "<concept>Minimal evaluation</concept>", "<concept>Other concept</concept>");
        var upload = new UploadTemplateHandler(store, _app.Time, catalog);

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
        var catalog = new TemplateCatalog(store);
        var upload = new UploadTemplateHandler(_app.Store, _app.Time, catalog);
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

    // An entry that completed with a template holds the stored text's parse (an upload of a taken id is refused), so a
    // later hand-over of another parse of a template with that id does not replace it.
    [Fact]
    public async Task GivenTemplateLoadedFromTheStore_WhenAnotherParseOfItIsWarmed_ThenLookupsKeepTheLoadedInstance()
    {
        var store = new CountingTemplateStore(_app.Store);
        var catalog = new TemplateCatalog(store);
        OperationalTemplate loaded = (await catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None))
            .ShouldNotBeNull();
        OperationalTemplate other = TemplateCatalog.Parse(OpenEhrTestRm.TemplateOptXml());
        other.ShouldNotBeSameAs(loaded);

        catalog.Warm(ApplicationHarness.TenantA, other);

        (await catalog.GetAsync(ApplicationHarness.TenantA, OpenEhrTestRm.TemplateId, CancellationToken.None)).ShouldBeSameAs(loaded);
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
        var catalog = new TemplateCatalog(store);

        StoredTemplateUnparseableException failure = await Should.ThrowAsync<StoredTemplateUnparseableException>(
            () => catalog.GetAsync(ApplicationHarness.TenantA, templateId, CancellationToken.None));

        (failure.LineNumber, failure.LinePosition).ShouldBe((line, position));
        failure.Message.ShouldBe(StoredTemplateUnparseableException.FixedMessage);
        failure.InnerException.ShouldBeNull();
        failure.ToString().ShouldNotContain(Marker);
        failure.ToString().ShouldNotContain(templateId);
        await Should.ThrowAsync<StoredTemplateUnparseableException>(
            () => catalog.GetAsync(ApplicationHarness.TenantA, templateId, CancellationToken.None));
        store.Reads.Count.ShouldBe(2);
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
