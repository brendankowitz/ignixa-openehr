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
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// A template a reload provisions is reserved for that reload from the moment it is stored: between its provisioning and
/// the reload's protection of the templates its engine depends on, no upload, replacement or deletion can change it, so the
/// reload installs its engine. A reload that does not install (refused, superseded, canceled, failed) releases its
/// reservation, and never touches the installed engine's protection.
/// </summary>
public sealed class BootstrapPendingReservationTests : IDisposable
{
    private const string CopyTemplateId = "Blood Pressure Copy";
    private const string CopyOptFile = "Blood Pressure Copy.opt";
    private const string FreshTemplateId = "Blood Pressure Fresh";
    private const string FreshOptFile = "Blood Pressure Fresh.opt";
    private const string ConflictTemplateId = "Blood Pressure Conflict";
    private const string ConflictOptFile = "Blood Pressure Conflict.opt";
    private const string UploadInUse =
        "A template with this template id already exists in the tenant and is used by stored compositions, so it cannot be replaced.";

    private const string ReplaceInUse = "The template is used by stored compositions, so it cannot be replaced.";
    private const string DeleteInUse = "The template is used by stored compositions, so it cannot be deleted.";

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly FhirIntegrationHarness _harness = new();
    private readonly OwnerSets _owners = new();
    private readonly ReplaceTemplateHandler _replace;
    private readonly DeleteTemplateHandler _delete;

    public BootstrapPendingReservationTests()
    {
        var options = new OpenEhrApplicationOptions();
        var catalog = new TemplateCatalog(_harness.Store, options);
        _replace = new ReplaceTemplateHandler(_harness.Store, _harness.Store, _harness.Time, catalog, options);
        _delete = new DeleteTemplateHandler(_harness.Store, _harness.Store, catalog);
    }

    private static string CopyOptText => WithTemplateId(BloodPressureOptText, CopyTemplateId);

    public void Dispose() => _harness.Dispose();

    // A live reload adds a template while another engine is installed. Right after the template is provisioned (before the
    // reload protects its engine's templates) an ordinary request tries to change it: it is refused, and the reload installs.
    [Theory]
    [InlineData("upload")]
    [InlineData("replace")]
    [InlineData("delete")]
    public async Task GivenATemplateAReloadJustProvisioned_WhenChangedBeforeTheReloadProtectsIt_ThenRefusedAndTheReloadInstalls(string change)
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        OpenEhrResult<TemplateView>? refused = null;
        var store = new ObservedLifecycleStore(_harness.Store, _owners)
        {
            BeforeProtect = async owner =>
            {
                if (owner == BootstrapFhirConnectHandler.ProtectionOwner && refused is null)
                {
                    refused = await ChangeAsync(change);
                }
            },
        };

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(store);

        refused.ShouldNotBeNull().Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(change switch
        {
            "upload" => UploadInUse,
            "replace" => ReplaceInUse,
            _ => DeleteInUse,
        }));
        (await StoredAsync(CopyTemplateId)).OptXml.ShouldBe(CopyOptText);
        result.Value.EngineRegistered.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        installed.ShouldNotBeSameAs(old);
        (await UploadAsync(Other(CopyOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
        _owners.PendingOwnersHoldingAnything().ShouldBeEmpty();
    }

    // One OPT of the reload differs from the tenant's stored template: the reload is refused, the template it added beside
    // it stays stored but is released, and the installed engine and its protection are untouched.
    [Fact]
    public async Task GivenAReloadRefusedBecauseAnOptDiffers_WhenItReturns_ThenItsReservationIsReleasedAndTheInstalledProtectionKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        string conflict = WithTemplateId(BloodPressureOptText, ConflictTemplateId);
        (await UploadAsync(Other(conflict))).IsSuccess.ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        _harness.Write(Tenant, "templates/" + ConflictOptFile, conflict);

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(new ObservedLifecycleStore(_harness.Store, _owners));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([$"The OPT file templates/{ConflictOptFile} differs from the tenant's stored template with its template id."]);
        await AssertNotInstalledAsync(old);
    }

    // The protection of the engine's templates is refused (a store answering a mismatch to that one request; every other
    // request reaches the store): the reload fails as "differs", makes no other "fhir-connect" request (no release of the
    // installed engine's protection), and releases its own reservation.
    [Fact]
    public async Task GivenAReloadWhoseProtectionIsRefused_WhenItReturns_ThenItFailsAsDiffersReleasesItsReservationAndKeepsTheOldEngine()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        var store = new ObservedLifecycleStore(_harness.Store, _owners)
        {
            ProtectOverride = (owner, templates, previous) =>
                owner == BootstrapFhirConnectHandler.ProtectionOwner && templates.Count > 0 && previous == 0
                    ? new TemplateProtectionResult([CopyTemplateId])
                    : null,
        };

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(store);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([$"The OPT file templates/{CopyOptFile} differs from the tenant's stored template with its template id."]);
        store.ProtectCalls(BootstrapFhirConnectHandler.ProtectionOwner).ShouldBe(1);
        await AssertNotInstalledAsync(old);
    }

    // A reload overtaken by a later one (the later one installs while it waits) changes neither the engine nor the
    // protection, and releases what it reserved: the template only it provisioned becomes replaceable.
    [Fact]
    public async Task GivenAReloadOvertakenByALaterOne_WhenItFinishes_ThenItChangesNeitherTheEngineNorTheProtectionAndReleasesItsReservation()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        FhirConnectTenantEngine? later = null;
        var store = new ObservedLifecycleStore(_harness.Store, _owners)
        {
            AfterProvision = async _ =>
            {
                File.Delete(Path.Combine(_harness.TenantFolder(Tenant), "templates", CopyOptFile));
                (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
                _harness.Registry.TryGet(Tenant, out later).ShouldBeTrue();
            },
        };

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(store);

        result.Value.EngineRegistered.ShouldBeFalse();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? current).ShouldBeTrue();
        current.ShouldBeSameAs(later.ShouldNotBeNull());
        _owners.PendingOwnersHoldingAnything().ShouldBeEmpty();
        _owners.Seen(BootstrapFhirConnectHandler.ProtectionOwner).ShouldBeFalse();
        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
    }

    // The request is canceled once the reload has provisioned: the protection step honours the token, so the reload stops
    // there, and its reservation is released all the same.
    [Fact]
    public async Task GivenAReloadCanceledAfterItProvisioned_WhenItStops_ThenItsReservationIsReleasedAndTheOldEngineKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        using var cancellation = new CancellationTokenSource();
        var store = new ObservedLifecycleStore(_harness.Store, _owners)
        {
            AfterProvision = async _ => await cancellation.CancelAsync(),
        };

        await Should.ThrowAsync<OperationCanceledException>(() => BootstrapOverAsync(store, cancellation.Token));

        await AssertNotInstalledAsync(old);
    }

    // An exception after provisioning and before the protection (where building the engine runs) leaves the reload; its
    // reservation is released on the way out.
    [Fact]
    public async Task GivenAReloadThatThrowsAfterItProvisioned_WhenItFails_ThenItsReservationIsReleasedAndTheOldEngineKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        var store = new ObservedLifecycleStore(_harness.Store, _owners)
        {
            AfterProvision = _ => throw new InvalidOperationException("Injected after provisioning."),
        };

        (await Should.ThrowAsync<InvalidOperationException>(() => BootstrapOverAsync(store))).Message.ShouldBe("Injected after provisioning.");

        await AssertNotInstalledAsync(old);
    }

    // Building the engine fails, after provisioning returned and before anything is protected for the engine: the reload
    // throws, its reservation is released (the template only it provisioned becomes replaceable), and the old engine and
    // its protection are kept.
    [Fact]
    public async Task GivenAReloadWhoseEngineBuildThrows_WhenItFails_ThenItsReservationIsReleasedAndTheOldEngineAndProtectionKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        var store = new ObservedLifecycleStore(_harness.Store, _owners);
        var handler = new BootstrapFhirConnectHandler(
            _harness.Settings,
            store,
            _harness.Upload,
            _harness.Registry,
            new OpenEhrApplicationOptions(),
            _harness.Time,
            BootstrapFhirConnectHandler.AttributesOrAbsent,
            (_, _, templates) =>
            {
                // Provisioning has returned: the copy is stored and reserved for this reload alone.
                templates.Select(template => template.TemplateId).ShouldContain(CopyTemplateId);
                _owners.PendingOwnersHoldingAnything().ShouldHaveSingleItem();
                throw new InvalidOperationException("Injected engine build failure.");
            });

        (await Should.ThrowAsync<InvalidOperationException>(() => handler.HandleAsync(new BootstrapFhirConnectCommand(Tenant), CancellationToken.None)))
            .Message.ShouldBe("Injected engine build failure.");

        store.ProtectCalls(BootstrapFhirConnectHandler.ProtectionOwner).ShouldBe(0);
        await AssertNotInstalledAsync(old);
    }

    // Canceled just after the engine's templates were protected: installing and narrowing finish regardless, and the
    // reservation is released.
    [Fact]
    public async Task GivenAReloadCanceledJustAfterItsProtection_WhenItFinishes_ThenItInstallsNarrowsAndReleasesItsReservation()
    {
        _harness.CopyBloodPressure(Tenant);
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        (await BootstrapOverAsync(new ObservedLifecycleStore(_harness.Store, _owners))).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? old).ShouldBeTrue();
        File.Delete(Path.Combine(_harness.TenantFolder(Tenant), "templates", CopyOptFile));
        using var cancellation = new CancellationTokenSource();
        var store = new ObservedLifecycleStore(_harness.Store, _owners)
        {
            AfterProtect = async (owner, result) =>
            {
                if (owner == BootstrapFhirConnectHandler.ProtectionOwner && result.IsSuccess && !cancellation.IsCancellationRequested)
                {
                    await cancellation.CancelAsync();
                }
            },
        };

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(store, cancellation.Token);

        result.Value.EngineRegistered.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        installed.ShouldNotBeSameAs(old);
        _owners.Of(BootstrapFhirConnectHandler.ProtectionOwner).ShouldBe([BloodPressureTemplateId]);
        _owners.PendingOwnersHoldingAnything().ShouldBeEmpty();
        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
    }

    // The narrowing after an install fails (the store refuses it): the reload throws, the new engine stays installed with
    // more protected than it needs, and the next reload narrows the protection to exactly its own templates.
    [Fact]
    public async Task GivenANarrowingThatFailed_WhenReloadedAgain_ThenTheProtectionIsExactlyTheNewEnginesTemplates()
    {
        _harness.CopyBloodPressure(Tenant);
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        (await BootstrapOverAsync(new ObservedLifecycleStore(_harness.Store, _owners))).IsSuccess.ShouldBeTrue();
        File.Delete(Path.Combine(_harness.TenantFolder(Tenant), "templates", CopyOptFile));
        var failing = new ObservedLifecycleStore(_harness.Store, _owners)
        {
            ProtectOverride = (owner, _, previous) => owner == BootstrapFhirConnectHandler.ProtectionOwner && previous == 1
                ? new TemplateProtectionResult([BloodPressureTemplateId])
                : null,
        };

        await Should.ThrowAsync<InvalidOperationException>(() => BootstrapOverAsync(failing));

        _harness.Registry.InstalledTemplates(Tenant).Keys.ShouldBe([BloodPressureTemplateId]);
        _owners.Of(BootstrapFhirConnectHandler.ProtectionOwner).ShouldBe([BloodPressureTemplateId, CopyTemplateId], ignoreOrder: true);
        _owners.PendingOwnersHoldingAnything().ShouldBeEmpty();
        (await UploadAsync(Other(CopyOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));

        (await BootstrapOverAsync(new ObservedLifecycleStore(_harness.Store, _owners))).Value.EngineRegistered.ShouldBeTrue();

        _owners.Of(BootstrapFhirConnectHandler.ProtectionOwner).ShouldBe([BloodPressureTemplateId]);
        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
    }

    // Eight reloads of one tenant at once, each held right after it provisioned: four read files whose copy template
    // differs from the stored one (refused), four read the tenant's files (the last of them to start is let through first
    // and installs; the others are then superseded). Afterwards no reload's pending owner holds anything, and the
    // installed-engine owner holds exactly the installed engine's templates.
    [Fact]
    public async Task GivenConcurrentReloadsThatInstallAreRefusedOrAreSuperseded_WhenAllFinish_ThenNoPendingOwnerHoldsAnything()
    {
        const int Reloads = 8;
        using var conflicting = new FhirIntegrationHarness();
        _harness.CopyBloodPressure(Tenant);
        _harness.Write(Tenant, "templates/" + CopyOptFile, CopyOptText);
        (await BootstrapOverAsync(new ObservedLifecycleStore(_harness.Store, _owners))).IsSuccess.ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + FreshOptFile, WithTemplateId(BloodPressureOptText, FreshTemplateId));
        conflicting.CopyBloodPressure(Tenant);
        conflicting.Write(Tenant, "templates/" + CopyOptFile, Other(CopyOptText));
        var arrived = new TaskCompletionSource[Reloads];
        var release = new TaskCompletionSource[Reloads];
        var reloads = new Task<OpenEhrResult<FhirConnectBootstrapView>>[Reloads];
        for (int i = 0; i < Reloads; i++)
        {
            int reload = i;
            arrived[reload] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            release[reload] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var store = new ObservedLifecycleStore(_harness.Store, _owners)
            {
                AfterProvision = async _ =>
                {
                    arrived[reload].SetResult();
                    await release[reload].Task;
                },
            };

            // Called in order, not on the thread pool: each takes its ticket synchronously, so reload i started before i + 1.
            FhirIntegrationSettings settings = reload % 2 == 0 ? _harness.Settings : conflicting.Settings;
            reloads[reload] = new BootstrapFhirConnectHandler(settings, store, _harness.Upload, _harness.Registry, new OpenEhrApplicationOptions(), _harness.Time)
                .HandleAsync(new BootstrapFhirConnectCommand(Tenant), CancellationToken.None);
        }

        await Task.WhenAll(arrived.Select(a => a.Task)).WaitAsync(Bound);
        const int Last = Reloads - 2;
        release[Last].SetResult();
        (await reloads[Last].WaitAsync(Bound)).Value.EngineRegistered.ShouldBeTrue();
        foreach (TaskCompletionSource other in release.Where((_, i) => i != Last))
        {
            other.SetResult();
        }

        OpenEhrResult<FhirConnectBootstrapView>[] results = await Task.WhenAll(reloads).WaitAsync(Bound);

        for (int i = 0; i < Reloads; i++)
        {
            if (i % 2 == 1)
            {
                results[i].Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([$"The OPT file templates/{CopyOptFile} differs from the tenant's stored template with its template id."], $"reload {i}");
            }
            else
            {
                results[i].Value.EngineRegistered.ShouldBe(i == Last, $"reload {i}");
            }
        }

        _owners.PendingOwners().Count.ShouldBe(Reloads + 1);
        _owners.PendingOwnersHoldingAnything().ShouldBeEmpty();

        // The mirror says every pending owner was released; the store itself must have no entry left for any of them.
        _harness.Store.ProtectionOwners(Tenant).ShouldBe([BootstrapFhirConnectHandler.ProtectionOwner]);
        _owners.Of(BootstrapFhirConnectHandler.ProtectionOwner)
            .ShouldBe(_harness.Registry.InstalledTemplates(Tenant).Keys, ignoreOrder: true);
        _owners.Of(BootstrapFhirConnectHandler.ProtectionOwner)
            .ShouldBe([BloodPressureTemplateId, CopyTemplateId, FreshTemplateId], ignoreOrder: true);
    }

    // Nothing the reload did shows: the old engine is installed, its template is protected, and the copy template the reload
    // provisioned is stored but released.
    private async Task AssertNotInstalledAsync(FhirConnectTenantEngine? old)
    {
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? current).ShouldBeTrue();
        current.ShouldBeSameAs(old);
        _owners.PendingOwnersHoldingAnything().ShouldBeEmpty();
        _owners.Seen(BootstrapFhirConnectHandler.ProtectionOwner).ShouldBeFalse();
        (await StoredAsync(CopyTemplateId)).OptXml.ShouldBe(CopyOptText);
        (await UploadAsync(Other(CopyOptText))).IsSuccess.ShouldBeTrue();
        (await UploadAsync(Other(BloodPressureOptText))).Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(UploadInUse));
    }

    private Task<OpenEhrResult<TemplateView>> ChangeAsync(string change) => change switch
    {
        "upload" => UploadAsync(Other(CopyOptText)),
        "replace" => _replace.HandleAsync(new ReplaceTemplateCommand(Tenant, CopyTemplateId, Other(CopyOptText)), CancellationToken.None),
        _ => _delete.HandleAsync(new DeleteTemplateCommand(Tenant, CopyTemplateId), CancellationToken.None),
    };

    // Returns optXml with its template id (the first <value> after <template_id>) replaced by templateId.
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

    // Bootstraps through a handler that reads, provisions and protects templates through store.
    private Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapOverAsync(ITemplateStore store, CancellationToken cancellationToken = default) =>
        new BootstrapFhirConnectHandler(_harness.Settings, store, _harness.Upload, _harness.Registry, new OpenEhrApplicationOptions(), _harness.Time)
            .HandleAsync(new BootstrapFhirConnectCommand(Tenant), cancellationToken);

    /// <summary>
    /// Each owner's protected set as the store holds it, followed from the <see cref="ITemplateLifecycle.ProtectAsync"/> and
    /// <see cref="ITemplateLifecycle.ProvisionAsync"/> calls made through <see cref="ObservedLifecycleStore"/> and their
    /// results (there is no port that lists owners). Thread-safe.
    /// </summary>
    private sealed class OwnerSets
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, HashSet<string>> _sets = new(StringComparer.Ordinal);

        public bool Seen(string owner)
        {
            lock (_gate)
            {
                return _sets.ContainsKey(owner);
            }
        }

        public IReadOnlyList<string> Of(string owner)
        {
            lock (_gate)
            {
                return _sets.TryGetValue(owner, out HashSet<string>? set) ? [.. set] : [];
            }
        }

        public IReadOnlyList<string> PendingOwners()
        {
            lock (_gate)
            {
                return [.. _sets.Keys.Where(IsPending)];
            }
        }

        public IReadOnlyList<string> PendingOwnersHoldingAnything()
        {
            lock (_gate)
            {
                return [.. _sets.Where(entry => IsPending(entry.Key) && entry.Value.Count > 0).Select(entry => entry.Key)];
            }
        }

        public void Protected(string owner, IEnumerable<string> templateIds, TemplateProtectionResult result)
        {
            lock (_gate)
            {
                if (result.IsSuccess)
                {
                    _sets[owner] = templateIds.ToHashSet(StringComparer.Ordinal);
                }
            }
        }

        public void Provisioned(string owner, IReadOnlyList<TemplateRecord> templates, TemplateProvisionResult result)
        {
            lock (_gate)
            {
                if (!_sets.TryGetValue(owner, out HashSet<string>? set))
                {
                    _sets[owner] = set = new HashSet<string>(StringComparer.Ordinal);
                }

                for (int i = 0; i < templates.Count; i++)
                {
                    if (result.Outcomes[i] != TemplateProvisionOutcome.Differs)
                    {
                        set.Add(templates[i].TemplateId);
                    }
                }
            }
        }

        private static bool IsPending(string owner) => owner.StartsWith(BootstrapFhirConnectHandler.PendingOwnerPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// The in-memory store's template store and lifecycle, recording every owner's set in <see cref="OwnerSets"/>, with
    /// steps run after a provision, before and after a protection, and a protection answer that replaces the store's (the
    /// store is then not called, as for a store that refuses it).
    /// </summary>
    private sealed class ObservedLifecycleStore(InMemoryOpenEhrStore inner, OwnerSets owners) : ITemplateStore, ITemplateLifecycle
    {
        private readonly Dictionary<string, int> _calls = new(StringComparer.Ordinal);

        public Func<string, Task> AfterProvision { get; init; } = _ => Task.CompletedTask;

        public Func<string, Task> BeforeProtect { get; init; } = _ => Task.CompletedTask;

        public Func<string, TemplateProtectionResult, Task> AfterProtect { get; init; } = (_, _) => Task.CompletedTask;

        /// <summary>
        /// Gets an answer that replaces the store's for a protection request, given its owner, its templates and how many
        /// requests for that owner came before; null lets the request reach the store.
        /// </summary>
        public Func<string, IReadOnlyDictionary<string, TemplateRevision>, int, TemplateProtectionResult?> ProtectOverride { get; init; } =
            (_, _, _) => null;

        /// <summary>Returns how many protection requests for <paramref name="owner"/> were made through this store.</summary>
        public int ProtectCalls(string owner)
        {
            lock (_calls)
            {
                return _calls.GetValueOrDefault(owner);
            }
        }

        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            inner.AddAsync(tenantId, templateRecord, cancellationToken);

        public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, templateId, cancellationToken);

        public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListSummariesAsync(tenantId, cancellationToken);

        public Task<TemplateChangeResult> ReplaceAsync(TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken) =>
            inner.ReplaceAsync(tenantId, replacement, cancellationToken);

        public Task<TemplateChangeResult> DeleteAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.DeleteAsync(tenantId, templateId, cancellationToken);

        public async Task<TemplateProtectionResult> ProtectAsync(
            TenantId tenantId, string owner, IReadOnlyDictionary<string, TemplateRevision> templates, CancellationToken cancellationToken)
        {
            await BeforeProtect(owner);
            int previous;
            lock (_calls)
            {
                previous = _calls.GetValueOrDefault(owner);
                _calls[owner] = previous + 1;
            }

            if (ProtectOverride(owner, templates, previous) is { } overridden)
            {
                return overridden;
            }

            TemplateProtectionResult result = await inner.ProtectAsync(tenantId, owner, templates, cancellationToken);
            owners.Protected(owner, templates.Keys, result);
            await AfterProtect(owner, result);
            return result;
        }

        public async Task<TemplateProvisionResult> ProvisionAsync(
            TenantId tenantId, string owner, IReadOnlyList<TemplateRecord> templates, CancellationToken cancellationToken)
        {
            TemplateProvisionResult result = await inner.ProvisionAsync(tenantId, owner, templates, cancellationToken);
            owners.Provisioned(owner, templates, result);
            await AfterProvision(owner);
            return result;
        }
    }
}
