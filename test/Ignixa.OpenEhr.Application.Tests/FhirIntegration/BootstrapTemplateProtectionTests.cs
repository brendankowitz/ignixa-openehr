// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Medino;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// A template the tenant's FHIR Connect bootstrap depends on cannot be replaced or deleted by any path (an upload of other
/// text, the replace and delete requests) while it is a dependency: each answers 409 as for a template a stored composition
/// uses, and the stored template and the installed engine are kept, so the operator's reload keeps working. A successful
/// reload moves the protection to its own templates, releasing the ones it dropped; a failed or superseded reload changes
/// neither the engine nor the protection.
/// </summary>
public sealed class BootstrapTemplateProtectionTests : IDisposable
{
    private const string CopyTemplateId = "Blood Pressure Copy";
    private const string CopyOptFile = "Blood Pressure Copy.opt";
    private const string UploadInUse =
        "A template with this template id already exists in the tenant and is used by stored compositions, so it cannot be replaced.";

    private const string ReplaceInUse = "The template is used by stored compositions, so it cannot be replaced.";
    private const string DeleteInUse = "The template is used by stored compositions, so it cannot be deleted.";

    private readonly FhirIntegrationHarness _harness = new();
    private readonly ReplaceTemplateHandler _replace;
    private readonly DeleteTemplateHandler _delete;

    public BootstrapTemplateProtectionTests()
    {
        var options = new OpenEhrApplicationOptions();
        var catalog = new TemplateCatalog(_harness.Store, options);
        _replace = new ReplaceTemplateHandler(_harness.Store, _harness.Store, _harness.Time, catalog, options);
        _delete = new DeleteTemplateHandler(_harness.Store, _harness.Store, catalog);
    }

    private static string CopyOptText => WithTemplateId(BloodPressureOptText, CopyTemplateId);

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenABootstrappedTemplateNoCompositionUses_WhenUploadedWithOtherText_ThenAlreadyExistsAndTheTemplateAndEngineAreKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        TemplateRecord stored = await StoredAsync(BloodPressureTemplateId);
        _harness.Time.Advance(TimeSpan.FromMinutes(5));

        OpenEhrResult<TemplateView> result = await UploadAsync(Other(BloodPressureOptText));

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
        await AssertKeptAsync(stored, installed);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenABootstrappedTemplateNoCompositionUses_WhenReplacedByTheAdminRequest_ThenAlreadyExistsAndTheTemplateAndEngineAreKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        TemplateRecord stored = await StoredAsync(BloodPressureTemplateId);
        _harness.Time.Advance(TimeSpan.FromMinutes(5));

        OpenEhrResult<TemplateView> result = await _replace.HandleAsync(
            new ReplaceTemplateCommand(Tenant, BloodPressureTemplateId, Other(BloodPressureOptText)), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(ReplaceInUse));
        await AssertKeptAsync(stored, installed);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenABootstrappedTemplateNoCompositionUses_WhenDeletedByTheAdminRequest_ThenAlreadyExistsAndTheTemplateAndEngineAreKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        TemplateRecord stored = await StoredAsync(BloodPressureTemplateId);

        OpenEhrResult<TemplateView> result = await _delete.HandleAsync(new DeleteTemplateCommand(Tenant, BloodPressureTemplateId), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(DeleteInUse));
        await AssertKeptAsync(stored, installed);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenABootstrappedTemplate_WhenUploadedAgainWithItsOwnText_ThenTheStoredMetadataIsAnsweredAndNothingChanges()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        TemplateRecord stored = await StoredAsync(BloodPressureTemplateId);
        _harness.Time.Advance(TimeSpan.FromMinutes(5));

        OpenEhrResult<TemplateView> result = await UploadAsync(BloodPressureOptText);

        result.Value.ShouldBe(TemplateView.From(stored));
        await AssertKeptAsync(stored, installed);
    }

    [Fact]
    public async Task GivenABootstrappedTenant_WhenATemplateTheBootstrapDoesNotUseIsUploadedWithOtherText_ThenItIsReplaced()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        (await UploadAsync(CopyOptText)).IsSuccess.ShouldBeTrue();

        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();

        (await StoredAsync(CopyTemplateId)).OptXml.ShouldBe(Other(CopyOptText));
    }

    [Fact]
    public async Task GivenATenantReloadedRepeatedly_WhenItsTemplateIsUploadedWithOtherText_ThenAlreadyExists()
    {
        _harness.CopyBloodPressure(Tenant);
        for (int reload = 0; reload < 3; reload++)
        {
            (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
        }

        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
    }

    [Fact]
    public async Task GivenATemplateDroppedFromTheBootstrapFiles_WhenReloaded_ThenItCanBeReplacedAndTheOthersStayProtected()
    {
        _harness.CopyBloodPressure(Tenant);
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        (await UploadAsync(Other(CopyOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
        File.Delete(Path.Combine(_harness.TenantFolder(Tenant), "templates", CopyOptFile));

        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();

        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
    }

    [Fact]
    public async Task GivenABootstrappedTenantWhoseFolderWasRemoved_WhenReloaded_ThenItsTemplatesCanBeReplacedAndDeleted()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        Directory.Delete(_harness.TenantFolder(Tenant), recursive: true);

        (await _harness.BootstrapAsync(Tenant)).Value.ShouldBe(FhirConnectBootstrapView.NoEngine);

        (await UploadAsync(Other(BloodPressureOptText))).IsSuccess.ShouldBeTrue();
        (await _delete.HandleAsync(new DeleteTemplateCommand(Tenant, BloodPressureTemplateId), CancellationToken.None)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAReloadThatFailsAsDiffers_WhenTheInstalledEnginesTemplateIsUploadedWithOtherText_ThenAlreadyExistsAndTheEngineIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        TemplateRecord stored = await StoredAsync(BloodPressureTemplateId);
        _harness.Write(Tenant, "templates/" + BloodPressureOptFile, Other(BloodPressureOptText));

        (await _harness.BootstrapAsync(Tenant)).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();

        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
        await AssertKeptAsync(stored, installed);
    }

    // The window between the reload's comparison and provisioning and its protection: a template the reload provisioned is
    // replaced by an ordinary upload before the reload protects it. The reload must fail as "differs", and the engine it
    // would have replaced must stay installed and protected.
    [Fact]
    public async Task GivenAnUploadOfOtherTextLandingAfterTheReloadProvisionedATemplate_WhenReloaded_ThenInvalidDiffersAndTheOldEngineAndItsProtectionAreKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        TemplateRecord stored = await StoredAsync(BloodPressureTemplateId);
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        var upload = new HookedUploadHandler(_harness.Upload, async provisioned =>
        {
            if (provisioned == CopyTemplateId)
            {
                (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
            }
        });

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapThroughAsync(upload);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            [$"The OPT file templates/{CopyOptFile} differs from the tenant's stored template with its template id."]);
        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
        await AssertKeptAsync(stored, installed);
    }

    // A reload that a later one overtakes (the later one installs first) changes neither the engine nor the protection: the
    // template only the overtaken reload read stays replaceable, and the later reload's template stays protected.
    [Fact]
    public async Task GivenAReloadOvertakenByALaterOne_WhenItFinishes_ThenItChangesNeitherTheEngineNorTheProtection()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        FhirConnectTenantEngine? later = null;
        var upload = new HookedUploadHandler(_harness.Upload, async provisioned =>
        {
            if (provisioned == CopyTemplateId)
            {
                File.Delete(Path.Combine(_harness.TenantFolder(Tenant), "templates", CopyOptFile));
                (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
                _harness.Registry.TryGet(Tenant, out later).ShouldBeTrue();
            }
        });

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapThroughAsync(upload);

        result.Value.EngineRegistered.ShouldBeFalse();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? current).ShouldBeTrue();
        current.ShouldBeSameAs(later.ShouldNotBeNull());
        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
    }

    // After every protection step of a reload that drops a template, while the old engine is still installed, every
    // template it was built over (the dropped one included) must still refuse a change: the old engine never serves a
    // template that can change under it, whatever the order of protecting, installing and narrowing.
    [Fact]
    public async Task GivenAReloadThatDropsATemplate_WhileTheOldEngineIsStillInstalled_ThenEveryTemplateItWasBuiltOverIsProtected()
    {
        _harness.CopyBloodPressure(Tenant);
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        File.Delete(Path.Combine(_harness.TenantFolder(Tenant), "templates", CopyOptFile));
        int checks = 0;
        var store = new HookedLifecycleStore(_harness.Store, async () =>
        {
            if (_harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed) && ReferenceEquals(installed, old))
            {
                checks++;
                (await UploadAsync(Other(CopyOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
                (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
            }
        });

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(store);

        result.Value.EngineRegistered.ShouldBeTrue();
        checks.ShouldBe(1);
        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
    }

    // As above for a reload that removes the engine: the protection is released only once no engine is installed.
    [Fact]
    public async Task GivenAReloadThatRemovesTheEngine_WhileTheOldEngineIsStillInstalled_ThenItsTemplatesAreProtected()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        Directory.Delete(_harness.TenantFolder(Tenant), recursive: true);
        int protections = 0;
        var store = new HookedLifecycleStore(_harness.Store, async () =>
        {
            protections++;
            if (_harness.Registry.TryGet(Tenant, out _))
            {
                (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
            }
        });

        (await BootstrapOverAsync(store)).Value.ShouldBe(FhirConnectBootstrapView.NoEngine);

        protections.ShouldBe(1);
        (await UploadAsync(Other(BloodPressureOptText))).IsSuccess.ShouldBeTrue();
    }

    // A template store without the lifecycle cannot replace or delete templates, so bootstrap has nothing to protect and
    // behaves as before.
    [Fact]
    public async Task GivenATemplateStoreWithoutTheLifecycle_WhenBootstrappedAndReloaded_ThenTheEngineIsInstalledEachTime()
    {
        _harness.CopyBloodPressure(Tenant);
        var store = new AddOnlyTemplateStore(_harness.Store);

        (await BootstrapOverAsync(store)).Value.EngineRegistered.ShouldBeTrue();
        (await BootstrapOverAsync(store)).Value.EngineRegistered.ShouldBeTrue();

        (await UploadAsync(Other(BloodPressureOptText))).IsSuccess.ShouldBeTrue();
    }

    // Once the tenant folder is confirmed absent, the removal of the engine is decided: a cancellation arriving then (here,
    // during the probe that confirms the absence) must not keep the old engine installed, with or without the lifecycle.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenCancellationAfterTheTenantFolderIsConfirmedAbsent_WhenReloaded_ThenTheEngineIsRemovedAnyway(bool withLifecycle)
    {
        _harness.CopyBloodPressure(Tenant);
        ITemplateStore store = withLifecycle ? _harness.Store : new AddOnlyTemplateStore(_harness.Store);
        (await BootstrapOverAsync(store)).Value.EngineRegistered.ShouldBeTrue();
        string tenantFolder = Path.GetFullPath(_harness.TenantFolder(Tenant));
        using var cancellation = new CancellationTokenSource();
        int tenantProbes = 0;
        var handler = new BootstrapFhirConnectHandler(
            _harness.Settings,
            store,
            _harness.Upload,
            _harness.Registry,
            new OpenEhrApplicationOptions(),
            path =>
            {
                if (!string.Equals(Path.GetFullPath(path), tenantFolder, StringComparison.Ordinal))
                {
                    return BootstrapFhirConnectHandler.AttributesOrAbsent(path);
                }

                // The second probe of the tenant folder confirms its absence; the request is canceled as it answers.
                if (++tenantProbes == 2)
                {
                    cancellation.Cancel();
                }

                return null;
            });

        OpenEhrResult<FhirConnectBootstrapView> result = await handler.HandleAsync(new BootstrapFhirConnectCommand(Tenant), cancellation.Token);

        result.Value.ShouldBe(FhirConnectBootstrapView.NoEngine);
        tenantProbes.ShouldBe(2);
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
        if (withLifecycle)
        {
            (await UploadAsync(Other(BloodPressureOptText))).IsSuccess.ShouldBeTrue();
        }
    }
    private static string WithTemplateId(string optXml, string templateId)
    {
        const string Value = "<value>Blood Pressure</value>";
        int at = optXml.IndexOf(Value, optXml.IndexOf("<template_id>", StringComparison.Ordinal), StringComparison.Ordinal);
        return string.Concat(optXml.AsSpan(0, at), $"<value>{templateId}</value>", optXml.AsSpan(at + Value.Length));
    }

    // Other text of the same template: a comment after the root element.
    private static string Other(string optXml) => optXml + "<!-- other -->";

    private Task<OpenEhrResult<TemplateView>> UploadAsync(string optXml) =>
        _harness.Upload.HandleAsync(new UploadTemplateCommand(Tenant, optXml), CancellationToken.None);

    private async Task<TemplateRecord> StoredAsync(string templateId) =>
        (await _harness.Store.GetAsync(Tenant, templateId, CancellationToken.None)).ShouldNotBeNull();

    private Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapThroughAsync(IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> upload) =>
        new BootstrapFhirConnectHandler(_harness.Settings, _harness.Store, upload, _harness.Registry, new OpenEhrApplicationOptions())
            .HandleAsync(new BootstrapFhirConnectCommand(Tenant), CancellationToken.None);

    // Bootstraps through a handler that reads and protects templates through store (the upload writes to the harness's store).
    private Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapOverAsync(ITemplateStore store) =>
        new BootstrapFhirConnectHandler(_harness.Settings, store, _harness.Upload, _harness.Registry, new OpenEhrApplicationOptions())
            .HandleAsync(new BootstrapFhirConnectCommand(Tenant), CancellationToken.None);

    // The stored template (its text, revision and created timestamp) and the installed engine are the ones before.
    private async Task AssertKeptAsync(TemplateRecord stored, FhirConnectTenantEngine? installed)
    {
        TemplateRecord current = await StoredAsync(stored.TemplateId);
        current.ShouldBe(stored);
        TemplateRevision.Of(current.OptXml).ShouldBe(TemplateRevision.Of(stored.OptXml));
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? engine).ShouldBeTrue();
        engine.ShouldBeSameAs(installed);
    }

    /// <summary>
    /// The upload bootstrap provisions through, running a step (another request) after each successful add-only upload,
    /// given the provisioned template id: a point between the reload's provisioning and its publication.
    /// </summary>
    private sealed class HookedUploadHandler(
        IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> inner, Func<string, Task> afterProvisioned)
        : IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>>
    {
        public async Task<OpenEhrResult<TemplateView>> HandleAsync(UploadTemplateCommand request, CancellationToken cancellationToken)
        {
            OpenEhrResult<TemplateView> result = await inner.HandleAsync(request, cancellationToken);
            if (request.AddOnly && result.IsSuccess)
            {
                await afterProvisioned(result.Value.TemplateId);
            }

            return result;
        }
    }

    /// <summary>The in-memory store's template store and lifecycle, running a step after each protection it applies.</summary>
    private sealed class HookedLifecycleStore(InMemoryOpenEhrStore inner, Func<Task> afterProtect) : ITemplateStore, ITemplateLifecycle
    {
        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            inner.AddAsync(tenantId, templateRecord, cancellationToken);

        public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, templateId, cancellationToken);

        public Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListAsync(tenantId, cancellationToken);

        public Task<TemplateChangeResult> ReplaceAsync(TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken) =>
            inner.ReplaceAsync(tenantId, replacement, cancellationToken);

        public Task<TemplateChangeResult> DeleteAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.DeleteAsync(tenantId, templateId, cancellationToken);

        public Task<TemplateProvisionResult> ProvisionAsync(
            TenantId tenantId, string owner, IReadOnlyList<TemplateRecord> templates, CancellationToken cancellationToken) =>
            inner.ProvisionAsync(tenantId, owner, templates, cancellationToken);

        public async Task<TemplateProtectionResult> ProtectAsync(
            TenantId tenantId, string owner, IReadOnlyDictionary<string, TemplateRevision> templates, CancellationToken cancellationToken)
        {
            TemplateProtectionResult result = await inner.ProtectAsync(tenantId, owner, templates, cancellationToken);
            await afterProtect();
            return result;
        }
    }

    /// <summary>The in-memory store's template store alone, as a store that cannot replace or delete templates offers it.</summary>
    private sealed class AddOnlyTemplateStore(InMemoryOpenEhrStore inner) : ITemplateStore
    {
        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            inner.AddAsync(tenantId, templateRecord, cancellationToken);

        public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, templateId, cancellationToken);

        public Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListAsync(tenantId, cancellationToken);
    }
}
