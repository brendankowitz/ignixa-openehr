// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The catalog's entries follow the order of the store's changes, not the order the handlers that made them return in: a
/// replacement that pauses after the store applied it, while a newer deletion or replacement completes, must not leave
/// its own (older) text cached when it resumes. Each pause is deterministic: the store applies the replacement, signals,
/// and returns only when the test releases it.
/// </summary>
public sealed class TemplateCatalogPublicationTests
{
    private const string TemplateId = "ignixa_publication.en.v1";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string First = WithConcept("First revision");
    private static readonly string Second = WithConcept("Second revision");

    private readonly ApplicationHarness _app = new();

    public TemplateCatalogPublicationTests() => _app.UploadOptions.Reupload = TemplateReuploadPolicy.ReplaceUnreferenced;

    [Fact]
    public async Task GivenAReplacementPausedAfterTheStoreAppliedIt_WhenTheTemplateIsDeletedBeforeItResumes_ThenTheCatalogDoesNotHoldTheReplacement()
    {
        await UploadAsync(Original);
        var pausing = new PausingTemplateStore(_app.Store);
        Task<OpenEhrResult<TemplateView>> replacing = Replace(pausing).HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, First), CancellationToken.None);
        await pausing.Applied;

        (await Delete().HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        pausing.Release();
        (await replacing).IsSuccess.ShouldBeTrue();

        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAReplacementPausedAfterTheStoreAppliedIt_WhenANewerReplacementCompletesBeforeItResumes_ThenTheCatalogAnswersTheNewerText()
    {
        await UploadAsync(Original);
        var pausing = new PausingTemplateStore(_app.Store);
        Task<OpenEhrResult<TemplateView>> replacing = Replace(pausing).HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, First), CancellationToken.None);
        await pausing.Applied;

        (await Replace(_app.Store).HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Second), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        pausing.Release();
        (await replacing).IsSuccess.ShouldBeTrue();

        await ShouldAnswerAsync(Second, "Second revision");
    }

    [Fact]
    public async Task GivenAnUploadReplacementPausedAfterTheStoreAppliedIt_WhenTheTemplateIsDeletedBeforeItResumes_ThenTheCatalogDoesNotHoldTheUpload()
    {
        await UploadAsync(Original);
        var pausing = new PausingTemplateStore(_app.Store);
        var upload = new UploadTemplateHandler(pausing, _app.UnitOfWork, _app.Time, _app.Templates, _app.Options, _app.UploadOptions);
        Task<OpenEhrResult<TemplateView>> uploading = upload.HandleAsync(new UploadTemplateCommand(Tenant, First), CancellationToken.None);
        await pausing.Applied;

        (await Delete().HandleAsync(new DeleteTemplateCommand(Tenant, TemplateId), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        pausing.Release();
        (await uploading).IsSuccess.ShouldBeTrue();

        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnUploadReplacementPausedAfterTheStoreAppliedIt_WhenANewerReplacementCompletesBeforeItResumes_ThenTheCatalogAnswersTheNewerText()
    {
        await UploadAsync(Original);
        var pausing = new PausingTemplateStore(_app.Store);
        var upload = new UploadTemplateHandler(pausing, _app.UnitOfWork, _app.Time, _app.Templates, _app.Options, _app.UploadOptions);
        Task<OpenEhrResult<TemplateView>> uploading = upload.HandleAsync(new UploadTemplateCommand(Tenant, First), CancellationToken.None);
        await pausing.Applied;

        (await Replace(_app.Store).HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Second), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        pausing.Release();
        (await uploading).IsSuccess.ShouldBeTrue();

        await ShouldAnswerAsync(Second, "Second revision");
    }

    private static string WithConcept(string concept) =>
        OptText.ReplaceFirst(Original, "<concept>Ignixa test composition</concept>", $"<concept>{concept}</concept>");

    // The parse and the revision the catalog answers both come from the expected text.
    private async Task ShouldAnswerAsync(string optXml, string concept)
    {
        CatalogTemplate held = (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();
        held.Revision.ShouldBe(TemplateRevision.Of(optXml));
        held.Template.Concept.ShouldBe(concept);
    }

    private ReplaceTemplateHandler Replace(ITemplateStore store) => new(store, _app.UnitOfWork, _app.Time, _app.Templates, _app.Options);

    private DeleteTemplateHandler Delete() => new(_app.Store, _app.UnitOfWork, _app.Templates);

    private async Task UploadAsync(string optXml) =>
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, optXml), CancellationToken.None)).IsSuccess.ShouldBeTrue();

    /// <summary>
    /// Delegates to the in-memory store; its first replacement, once the store has applied it, signals
    /// <see cref="Applied"/> and returns only after <see cref="Release"/>.
    /// </summary>
    private sealed class PausingTemplateStore(InMemoryOpenEhrStore inner) : ITemplateStore, ITemplateLifecycle
    {
        private readonly TaskCompletionSource _applied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _replacements;

        public Task Applied => _applied.Task;

        public void Release() => _released.SetResult();

        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            inner.AddAsync(tenantId, templateRecord, cancellationToken);

        public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, templateId, cancellationToken);

        public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListSummariesAsync(tenantId, cancellationToken);

        public async Task<TemplateChangeResult> ReplaceAsync(TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken)
        {
            TemplateChangeResult result = await inner.ReplaceAsync(tenantId, replacement, cancellationToken);
            if (Interlocked.Increment(ref _replacements) == 1)
            {
                _applied.SetResult();
                await _released.Task;
            }

            return result;
        }

        public Task<TemplateChangeResult> DeleteAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.DeleteAsync(tenantId, templateId, cancellationToken);

        public Task<TemplateProvisionResult> ProvisionAsync(
            TenantId tenantId, string owner, IReadOnlyList<TemplateRecord> templates, CancellationToken cancellationToken) =>
            inner.ProvisionAsync(tenantId, owner, templates, cancellationToken);

        public Task<TemplateProtectionResult> ProtectAsync(
            TenantId tenantId, string owner, IReadOnlyDictionary<string, TemplateRevision> templates, CancellationToken cancellationToken) =>
            inner.ProtectAsync(tenantId, owner, templates, cancellationToken);
    }
}
