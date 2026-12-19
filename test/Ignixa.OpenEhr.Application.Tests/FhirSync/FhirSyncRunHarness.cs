// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.FhirIntegration;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// The FHIR sync job over the real engine and the in-memory store (<see cref="FhirIntegrationHarness"/>, the blood
/// pressure template and mappings) and a <see cref="FakeFhirSourceClient"/> that serves history pages built from the
/// vendored blood pressure Observation. The tenant syncs from <see cref="FhirIntegrationHarness.SourceBaseUrl"/> with
/// <see cref="Options"/>, which a test may change before <see cref="RunAsync"/>.
/// </summary>
internal sealed class FhirSyncRunHarness : IDisposable
{
    public const string Base = FhirIntegrationHarness.SourceBaseUrl;

    public static readonly TenantId Tenant = FhirIntegrationHarness.Tenant;

    /// <summary>
    /// When the fixture's resources were last updated (offsets of at most 2 minutes are added): inside every window the
    /// tests plan, including, after a first run, the overlap the next run reads again. The harness clock starts at
    /// 04:05:06.789 and Skew is 30 s, so a first window ends at 04:04:36.789, and a run a minute or two after a checkpoint
    /// starts its window at 03:59:36.789 or 04:01:36.789 (Overlap is 5 minutes).
    /// </summary>
    public static readonly DateTimeOffset Updated = new(2026, 12, 15, 4, 2, 0, TimeSpan.Zero);

    /// <param name="purgeKeys">The purge keys of the store (<see cref="FhirIntegrationHarness"/>); null for none.</param>
    public FhirSyncRunHarness(IPurgeKeyProvider? purgeKeys = null)
    {
        Integration = new FhirIntegrationHarness(purgeKeys: purgeKeys);
    }

    public FhirIntegrationHarness Integration { get; }

    public FakeFhirSourceClient Source { get; } = new();

    public FhirSyncMetrics Metrics { get; } = new();

    public FhirSyncTenantOptions Options { get; } = new()
    {
        TenantId = FhirIntegrationHarness.Tenant.Value,
        InitialStart = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
        TemplateId = FhirIntegrationHarness.BloodPressureTemplateId,
        MaxAttempts = 3,
    };

    public InMemoryOpenEhrStore Store => Integration.Store;

    public ManualTimeProvider Time => Integration.Time;

    public Task BootstrapAsync()
    {
        Integration.CopyBloodPressure(Tenant);
        return Integration.BootstrapAsync(Tenant);
    }

    /// <summary>
    /// Bootstraps the tenant again with the blood pressure model's <c>description</c> mapping made one-way (FHIR to
    /// openEHR) and reading the family name of the resource's subject
    /// (<c>$resource.subject.resolve().ofType(Patient).name.family</c>) instead of <c>code.text</c>: a resource that maps
    /// nothing else (<see cref="OtherObservation"/>) has content only when its Patient is in the source.
    /// </summary>
    public async Task MapDescriptionFromPatientAsync()
    {
        string model = Path.Combine(Integration.TenantFolder(Tenant), "mappings", "blood-pressure.model.yml");
        string text = await File.ReadAllTextAsync(model, CancellationToken.None);
        const string Description = "- name: \"description\"";
        const string CodeText = "fhir: \"$resource.code.text\"";
        text.ShouldContain(Description);
        text.ShouldContain(CodeText);
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        text = text
            .Replace(Description, $"{Description}{newLine}    unidirectional: \"fhir->openehr\"", StringComparison.Ordinal)
            .Replace(CodeText, "fhir: \"$resource.subject.resolve().ofType(Patient).name.family\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(model, text, CancellationToken.None);
        OpenEhrResult<FhirConnectBootstrapView> bootstrapped = await Integration.BootstrapAsync(Tenant);
        bootstrapped.IsSuccess.ShouldBeTrue(bootstrapped.IsSuccess ? null : string.Join(" ", ((OpenEhrProblem.Invalid)bootstrapped.Problem).Errors));
    }

    /// <summary>
    /// Bootstraps the tenant again with the blood pressure observation model's mappings replaced by one: the resource's
    /// <c>subject</c> followed as a Patient reference, whose <c>name.family</c> is the description. With its Patient in
    /// the source, <see cref="ObservationOfPatient"/> then converts losslessly (no issue): the engine consumes every one of
    /// its elements and the Patient's name. With <paramref name="element"/> the Patient is followed through that element
    /// of the resource instead (<c>focus</c>, which is not a subject element).
    /// </summary>
    public async Task MapOnlyTheSubjectsFamilyNameAsync(string element = "subject")
    {
        string model = Path.Combine(Integration.TenantFolder(Tenant), "mappings", "blood-pressure.model.yml");
        string text = await File.ReadAllTextAsync(model, CancellationToken.None);
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        int mappings = text.IndexOf($"{newLine}mappings:", StringComparison.Ordinal);
        mappings.ShouldBeGreaterThan(0);
        string[] lines =
        [
            "mappings:",
            "  - name: \"subjectFamily\"",
            "    unidirectional: \"fhir->openehr\"",
            "    with:",
            $"      fhir: \"$resource.{element}\"",
            "      openehr: \"$archetype/data[at0001]/events[at0006]/data[at0003]\"",
            "    reference:",
            "      resourceType: \"Patient\"",
            "      mappings:",
            "        - name: \"family\"",
            "          with:",
            "            fhir: \"name.family\"",
            "            openehr: \"items[at0033]\"",
        ];
        await File.WriteAllTextAsync(model, text[..(mappings + newLine.Length)] + string.Join(newLine, lines) + newLine, CancellationToken.None);
        OpenEhrResult<FhirConnectBootstrapView> bootstrapped = await Integration.BootstrapAsync(Tenant);
        bootstrapped.IsSuccess.ShouldBeTrue(bootstrapped.IsSuccess ? null : string.Join(" ", ((OpenEhrProblem.Invalid)bootstrapped.Problem).Errors));
    }

    /// <summary>
    /// Bootstraps the tenant again with three more mappings in the blood pressure composition model, whose start is the
    /// source Bundle, each reading the Bundle's Patient entry directly: its family name
    /// (<c>$resource.entry.resource.ofType(Patient).name.family</c>, one-way) as the description, and its
    /// <c>meta.lastUpdated</c> as the observation's mandatory history origin and event time (which a mapping of the
    /// Bundle cannot take from an Observation's <c>effective</c>). They follow no reference, so a resource alone reports
    /// no <c>unresolved-reference</c> issue for them, yet the Bundle it is hydrated into gains that content from its
    /// Patient entry: <see cref="OtherObservation"/> maps nothing alone and its Patient's name when hydrated.
    /// </summary>
    public async Task MapTheBundlesPatientFamilyNameAsync()
    {
        string model = Path.Combine(Integration.TenantFolder(Tenant), "mappings", "blood-pressure-parent.model.yml");
        string text = await File.ReadAllTextAsync(model, CancellationToken.None);
        text.ShouldContain("structureDefinition: http://hl7.org/fhir/StructureDefinition/Bundle");
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string[] lines =
        [
            "  - name: \"bundlePatientFamily\"",
            "    unidirectional: \"fhir->openehr\"",
            "    with:",
            "      fhir: \"$resource.entry.resource.ofType(Patient).name.family\"",
            "      openehr: \"$composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]/data[at0003]/items[at0033]\"",
            "  - name: \"bundlePatientOrigin\"",
            "    unidirectional: \"fhir->openehr\"",
            "    with:",
            "      fhir: \"$resource.entry.resource.ofType(Patient).meta.lastUpdated\"",
            "      openehr: \"$composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/origin\"",
            "  - name: \"bundlePatientTime\"",
            "    unidirectional: \"fhir->openehr\"",
            "    with:",
            "      fhir: \"$resource.entry.resource.ofType(Patient).meta.lastUpdated\"",
            "      openehr: \"$composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]/time\"",
        ];
        await File.WriteAllTextAsync(model, text.TrimEnd() + newLine + newLine + string.Join(newLine, lines) + newLine, CancellationToken.None);
        OpenEhrResult<FhirConnectBootstrapView> bootstrapped = await Integration.BootstrapAsync(Tenant);
        bootstrapped.IsSuccess.ShouldBeTrue(bootstrapped.IsSuccess ? null : string.Join(" ", ((OpenEhrProblem.Invalid)bootstrapped.Problem).Errors));
    }

    /// <summary>
    /// Bootstraps the tenant again with three more mappings in the blood pressure composition model, whose start is the
    /// source Bundle, each reading the Bundle entry whose <c>fullUrl</c> is <paramref name="fullUrl"/> (the resource's own
    /// entry in the sync job's hydration Bundle): its <c>id</c> (one-way) as the description, and its
    /// <c>meta.lastUpdated</c> as the observation's history origin and event time. None reads the Patient, and none maps
    /// anything of a resource converted alone, which has no entries: <see cref="OtherObservation"/> maps nothing alone and
    /// its own id and time in the hydration Bundle, whatever the Patient entry holds.
    /// </summary>
    public async Task MapTheBundlesEntryAsync(string fullUrl)
    {
        string model = Path.Combine(Integration.TenantFolder(Tenant), "mappings", "blood-pressure-parent.model.yml");
        string text = await File.ReadAllTextAsync(model, CancellationToken.None);
        text.ShouldContain("structureDefinition: http://hl7.org/fhir/StructureDefinition/Bundle");
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string entry = $"$resource.entry.where(fullUrl = '{fullUrl}').resource";
        string[] lines =
        [
            "  - name: \"bundleEntryId\"",
            "    unidirectional: \"fhir->openehr\"",
            "    with:",
            $"      fhir: \"{entry}.id\"",
            "      openehr: \"$composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]/data[at0003]/items[at0033]\"",
            "  - name: \"bundleEntryOrigin\"",
            "    unidirectional: \"fhir->openehr\"",
            "    with:",
            $"      fhir: \"{entry}.meta.lastUpdated\"",
            "      openehr: \"$composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/origin\"",
            "  - name: \"bundleEntryTime\"",
            "    unidirectional: \"fhir->openehr\"",
            "    with:",
            $"      fhir: \"{entry}.meta.lastUpdated\"",
            "      openehr: \"$composition/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]/time\"",
        ];
        await File.WriteAllTextAsync(model, text.TrimEnd() + newLine + newLine + string.Join(newLine, lines) + newLine, CancellationToken.None);
        OpenEhrResult<FhirConnectBootstrapView> bootstrapped = await Integration.BootstrapAsync(Tenant);
        bootstrapped.IsSuccess.ShouldBeTrue(bootstrapped.IsSuccess ? null : string.Join(" ", ((OpenEhrProblem.Invalid)bootstrapped.Problem).Errors));
    }

    /// <summary>
    /// Builds the handler over the harness, with a unit of work, ingestion store or versioned object store (the committer's
    /// reads of compositions and EHR_STATUS versions) in place of the in-memory store's, and a clock in place of
    /// <see cref="Time"/> for the handler alone (its run deadline, say).
    /// </summary>
    public RunFhirSyncHandler Handler(
        IOpenEhrUnitOfWork? unitOfWork = null,
        IIngestionStore? ingestion = null,
        TimeProvider? timeProvider = null,
        IVersionedObjectStore? versionedObjects = null) =>
        new(
            SyncSettings(),
            Source,
            Committer(unitOfWork, ingestion, versionedObjects),
            Integration.Registry,
            ingestion ?? Store,
            timeProvider ?? Time,
            Metrics);

    /// <summary>
    /// Commits <paramref name="resource"/> as <c>$commit</c> does (a separate writer from the sync job, straight to the
    /// in-memory store), asserting it succeeded.
    /// </summary>
    public async Task<CommitFhirView> CommitAsync(string resource)
    {
        OpenEhrResult<CommitFhirView> committed = await Committer()
            .CommitAsync(Tenant, FhirIntegrationHarness.Utf8(resource), FhirVersion.R4, FhirIntegrationHarness.BloodPressureTemplateId, CancellationToken.None);
        committed.IsSuccess.ShouldBeTrue(committed.IsSuccess ? null : committed.Problem.ToString());
        return committed.Value;
    }

    public Task<OpenEhrResult<FhirSyncRunView>> RunAsync(TenantId? tenantId = null) =>
        Handler().HandleAsync(new RunFhirSyncCommand(tenantId ?? Tenant), CancellationToken.None);

    /// <summary>
    /// Links the EHR of the Patient <paramref name="from"/> to the Patient <paramref name="to"/> of the same source, by an
    /// EHR_STATUS update straight to the store (as another writer would).
    /// </summary>
    public Task RelinkAsync(string from, string to) =>
        UpdateEhrStatusAsync(from, status => status.Subject = FhirSubjectReference.ForPatient(Base, to));

    /// <summary>
    /// Sets <c>is_modifiable</c> of the EHR of the Patient <paramref name="patient"/>, by an EHR_STATUS update straight to
    /// the store (as another writer would): an EHR that is not modifiable refuses every composition change.
    /// </summary>
    public Task SetModifiableAsync(string patient, bool isModifiable) =>
        UpdateEhrStatusAsync(patient, status => status.IsModifiable = isModifiable);

    /// <summary>
    /// Links the EHR of the Patient <paramref name="from"/> to the Patient <paramref name="to"/> and makes it not
    /// modifiable, in one EHR_STATUS update straight to the store (as another writer would).
    /// </summary>
    public Task RelinkAndLockAsync(string from, string to) =>
        UpdateEhrStatusAsync(from, status =>
        {
            status.Subject = FhirSubjectReference.ForPatient(Base, to);
            status.IsModifiable = false;
        });

    /// <summary>The uid of the EHR_STATUS of the EHR now linked to the Patient <paramref name="patient"/>.</summary>
    public async Task<Guid> EhrStatusUidAsync(string patient)
    {
        Guid ehrId = (await Store.FindEhrIdAsync(Tenant, new SubjectKey(Base, patient), CancellationToken.None)).ShouldNotBeNull();
        return (await Store.GetAsync(Tenant, ehrId, CancellationToken.None)).ShouldNotBeNull().EhrStatusUid;
    }

    /// <summary>
    /// Changes the id scheme of the subject of the EHR of the Patient <paramref name="patient"/> to
    /// <paramref name="scheme"/>, keeping its key (the source base URL and the Patient's id) and its party type, by an
    /// EHR_STATUS update straight to the store (as another writer would): the EHR is still found by the Patient's key, but
    /// its subject is no longer a FHIR Patient link.
    /// </summary>
    public Task ChangeSubjectSchemeAsync(string patient, string scheme) =>
        UpdateEhrStatusAsync(patient, status => status.Subject = new PartySelf
        {
            ExternalRef = new PartyRef
            {
                Namespace = Base,
                Type = FhirSubjectReference.PartyType,
                Id = new GenericId { Value = patient, Scheme = scheme },
            },
        });

    /// <summary>
    /// Changes the party type of the subject of the EHR of the Patient <paramref name="patient"/> to
    /// <paramref name="partyType"/>, keeping its key (the source base URL and the Patient's id) and its id scheme, by an
    /// EHR_STATUS update straight to the store (as another writer would): the EHR is still found by the Patient's key, but
    /// its subject is no longer a FHIR Patient link.
    /// </summary>
    public Task ChangeSubjectPartyTypeAsync(string patient, string partyType) =>
        UpdateEhrStatusAsync(patient, status => status.Subject = new PartySelf
        {
            ExternalRef = new PartyRef
            {
                Namespace = Base,
                Type = partyType,
                Id = new GenericId { Value = patient, Scheme = FhirSubjectReference.Scheme },
            },
        });

    private async Task UpdateEhrStatusAsync(string patient, Action<EhrStatus> change)
    {
        Guid ehrId = (await Store.FindEhrIdAsync(Tenant, new SubjectKey(Base, patient), CancellationToken.None)).ShouldNotBeNull();
        EhrRecord ehr = (await Store.GetAsync(Tenant, ehrId, CancellationToken.None)).ShouldNotBeNull();
        VersionRecord status = (await Store.GetLatestVersionAsync(Tenant, ehrId, ehr.EhrStatusUid, CancellationToken.None)).ShouldNotBeNull();
        var data = (EhrStatus)status.Data!;
        change(data);
        var options = new OpenEhrApplicationOptions();
        var update = new UpdateEhrStatusHandler(Store, Store, Store, new ConfiguredSystemIdProvider(options), options, Time);
        (await update.HandleAsync(new UpdateEhrStatusCommand(Tenant, ehrId, status.Uid, data, AuditInput.Empty), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
    }

    /// <summary>
    /// Commits a new version of the composition associated with the Observation <paramref name="id"/>, its latest content
    /// changed by <paramref name="change"/>, through the composition update route (a writer other than the FHIR paths).
    /// </summary>
    public async Task UpdateCompositionAsync(string id, Action<Composition> change)
    {
        SourceAssociation association = (await Store.GetAssociationAsync(Tenant, new SourceResourceKey(Base, "Observation", id), CancellationToken.None))
            .ShouldNotBeNull();
        VersionRecord latest = (await Store.GetLatestVersionAsync(Tenant, association.EhrId, association.VersionedObjectUid, CancellationToken.None))
            .ShouldNotBeNull();
        var composition = (Composition)latest.Data!;
        change(composition);
        var options = new OpenEhrApplicationOptions();
        var update = new UpdateCompositionHandler(
            Store, Store, Store, new ConfiguredSystemIdProvider(options), options, Time, new TemplateCatalog(Store, options), new TenantCodeMembershipRegistry());
        OpenEhrResult<VersionView> updated = await update.HandleAsync(
            new UpdateCompositionCommand(Tenant, association.EhrId, association.VersionedObjectUid, latest.Uid, composition, AuditInput.Empty),
            CancellationToken.None);
        updated.IsSuccess.ShouldBeTrue(updated.IsSuccess ? null : updated.Problem.ToString());
    }

    /// <summary>
    /// Deletes the composition associated with the Observation <paramref name="id"/> through the composition delete route
    /// (a writer other than the FHIR paths), with <paramref name="description"/> (a caller's own text) as its commit audit
    /// description, or none.
    /// </summary>
    public async Task DeleteCompositionAsync(string id, string? description = null)
    {
        SourceAssociation association = (await Store.GetAssociationAsync(Tenant, new SourceResourceKey(Base, "Observation", id), CancellationToken.None))
            .ShouldNotBeNull();
        VersionRecord latest = (await Store.GetLatestVersionAsync(Tenant, association.EhrId, association.VersionedObjectUid, CancellationToken.None))
            .ShouldNotBeNull();
        var options = new OpenEhrApplicationOptions();
        var delete = new DeleteCompositionHandler(Store, Store, Store, new ConfiguredSystemIdProvider(options), options, Time);
        OpenEhrResult<VersionView> deleted = await delete.HandleAsync(
            new DeleteCompositionCommand(
                Tenant,
                association.EhrId,
                latest.Uid,
                description is null ? AuditInput.Empty : new AuditInput(Description: new DvText { Value = description })),
            CancellationToken.None);
        deleted.IsSuccess.ShouldBeTrue(deleted.IsSuccess ? null : deleted.Problem.ToString());
    }

    /// <summary>
    /// The FHIR source versions of the versions of the composition associated with the Observation <paramref name="id"/>,
    /// oldest first: each <c>FEEDER_AUDIT</c>'s originating item id, <c>DELETED</c> for a deletion and <c>none</c> for a
    /// version without a <c>FEEDER_AUDIT</c>.
    /// </summary>
    public async Task<string[]> SourceVersionsAsync(string id)
    {
        SourceAssociation association = (await Store.GetAssociationAsync(Tenant, new SourceResourceKey(Base, "Observation", id), CancellationToken.None))
            .ShouldNotBeNull();
        IReadOnlyList<VersionRecord> versions = await Store.GetVersionsAsync(Tenant, association.EhrId, association.VersionedObjectUid, CancellationToken.None);
        return [.. versions.Select(v => v.IsDeleted
            ? "DELETED"
            : ((Composition)v.Data!).FeederAudit?.OriginatingSystemItemIds?[0].Id ?? "none")];
    }

    /// <summary>The window the next run plans, from the stored checkpoint and the current time.</summary>
    public async Task<FhirSyncWindow> NextWindowAsync()
    {
        DateTimeOffset? checkpoint = await Store.GetCheckpointAsync(Tenant, Base, CancellationToken.None);
        SyncSettings().TryGetTenant(Tenant, out FhirSyncTenant? tenant).ShouldBeTrue();
        return FhirSyncWindow.Plan(tenant!, checkpoint, Time);
    }

    /// <summary>
    /// Serves <paramref name="pages"/> as the history of the next window: the first at the window's first page, each
    /// linking to the next at <c>{Base}/_history?page=n</c>. Returns the URIs of the pages.
    /// </summary>
    public async Task<string[]> ServeHistoryAsync(params string[][] pages)
    {
        FhirSyncWindow window = await NextWindowAsync();
        SyncSettings().TryGetTenant(Tenant, out FhirSyncTenant? tenant).ShouldBeTrue();
        string[] uris = [.. pages.Select((_, i) => i == 0 ? window.FirstPageUri(tenant!).AbsoluteUri : PageUri(i + 1))];
        for (int i = 0; i < pages.Length; i++)
        {
            Source.Serve(uris[i], HistoryPage(i + 1 < pages.Length ? uris[i + 1] : null, pages[i]));
        }

        return uris;
    }

    public FakeFhirSourceClient ServePatient(string id) => Source.Serve($"{Base}/Patient/{id}", Patient(id));

    /// <summary>
    /// Serves <paramref name="entries"/> as the source's whole system history, whatever window is asked for: a history
    /// request answers the entries whose instant (<c>meta.lastUpdated</c>, or a deletion's <c>response.lastModified</c>)
    /// is from its <c>_since</c> to its <c>_until</c>, both inclusive as FHIR's, newest first, <c>_count</c> to a page;
    /// each page links to the next with the same <c>_since</c>, <c>_until</c> and <c>_count</c> and the page number
    /// (<c>_page</c>). A page larger than the tenant's <see cref="FhirSyncTenantOptions.MaxResponseBytes"/> (as
    /// <see cref="Options"/> holds it when the page is requested) is answered as <see cref="HttpFhirSourceClient"/> answers
    /// it, with <see cref="FhirSourceRead.TooLarge"/>.
    /// </summary>
    public void ServeHistorySource(params string[] entries)
    {
        (DateTimeOffset Instant, string Entry)[] history = [.. entries.Select(entry => (EntryInstant(entry), entry)).OrderByDescending(e => e.Item1)];
        Source.ServePrefix($"{Base}/_history?", uri =>
        {
            Dictionary<string, string> query = uri.Query.TrimStart('?').Split('&')
                .Select(parameter => parameter.Split('=', 2))
                .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]), StringComparer.Ordinal);
            DateTimeOffset since = DateTimeOffset.Parse(query["_since"], CultureInfo.InvariantCulture);
            DateTimeOffset until = DateTimeOffset.Parse(query["_until"], CultureInfo.InvariantCulture);
            int count = int.Parse(query["_count"], CultureInfo.InvariantCulture);
            int page = query.TryGetValue("_page", out string? number) ? int.Parse(number, CultureInfo.InvariantCulture) : 1;
            string[] window = [.. history.Where(e => since <= e.Instant && e.Instant <= until).Select(e => e.Entry)];
            string? next = page * count < window.Length
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Base}/_history?_since={Uri.EscapeDataString(query["_since"])}&_until={Uri.EscapeDataString(query["_until"])}&_count={count}&_page={page + 1}")
                : null;
            string json = HistoryPage(next, [.. window.Skip((page - 1) * count).Take(count)]);
            byte[] body = FhirIntegrationHarness.Utf8(json);
            return body.Length > Options.MaxResponseBytes
                ? new FhirSourceRead.TooLarge()
                : new FhirSourceRead.Succeeded(body);
        });
    }

    public static string PageUri(int page) => string.Create(CultureInfo.InvariantCulture, $"{Base}/_history?page={page}");

    public static string HistoryPage(string? next, params string[] entries) =>
        new JsonObject
        {
            ["resourceType"] = "Bundle",
            ["type"] = "history",
            ["link"] = next is null ? new JsonArray() : new JsonArray(new JsonObject { ["relation"] = "next", ["url"] = next }),
            ["entry"] = new JsonArray([.. entries.Select(entry => JsonNode.Parse(entry))]),
        }.ToJsonString();

    /// <summary>The blood pressure Observation <paramref name="id"/> version <paramref name="version"/> of Patient <paramref name="patient"/>.</summary>
    public static string Observation(string id, string version, string patient = "p1", int minutes = 0) =>
        WithLastUpdated(FhirIntegrationHarness.BloodPressureObservationWith(id, version, $"Patient/{patient}"), minutes);

    /// <summary>
    /// An Observation of a code the blood pressure mappings do not cover, whose subject is <paramref name="subject"/> (none
    /// when null).
    /// </summary>
    public static string OtherObservation(string id, string version, string? subject = "Patient/p1")
    {
        JsonObject observation = JsonNode.Parse(
            $$$"""{"resourceType":"Observation","id":"{{{id}}}","meta":{"versionId":"{{{version}}}"},"status":"final","code":{"coding":[{"system":"http://loinc.org","code":"8867-4"}]}}""")!.AsObject();
        if (subject is not null)
        {
            observation["subject"] = new JsonObject { ["reference"] = subject };
        }

        return WithLastUpdated(observation.ToJsonString(), minutes: 0);
    }

    /// <summary>
    /// An Observation <paramref name="id"/> version <paramref name="version"/> of Patient <paramref name="patient"/> that
    /// holds only its identity, an effective time and its subject: with <see cref="MapOnlyTheSubjectsFamilyNameAsync"/>
    /// and its Patient in the source, it converts losslessly.
    /// </summary>
    public static string ObservationOfPatient(string id, string version, string patient = "p1") =>
        ObservationOfSubject(id, version, $"Patient/{patient}");

    /// <summary>
    /// <see cref="ObservationOfPatient"/> with <paramref name="reference"/> as its subject's reference as written (a
    /// versioned one, <c>Patient/p1/_history/1</c>, say).
    /// </summary>
    public static string ObservationOfSubject(string id, string version, string reference) =>
        WithLastUpdated(
            $$$"""{"resourceType":"Observation","id":"{{{id}}}","meta":{"versionId":"{{{version}}}"},"effectiveDateTime":"2024-05-01T09:30:00+02:00","subject":{"reference":"{{{reference}}}"}}""",
            minutes: 0);

    /// <summary>
    /// The blood pressure Observation <paramref name="id"/> without its readings (components), whose subject is
    /// <paramref name="subject"/>: with <see cref="MapDescriptionFromPatientAsync"/>, its only content is its Patient's
    /// family name.
    /// </summary>
    public static string ObservationWithoutReadings(string id, string version, string subject = "Patient/p1")
    {
        JsonObject observation = JsonNode.Parse(Observation(id, version))!.AsObject();
        observation.Remove("component");
        observation["subject"] = new JsonObject { ["reference"] = subject };
        return observation.ToJsonString();
    }

    public static string Patient(string id, string? servedId = null, string? family = "Example", string version = "1") =>
        WithLastUpdated(
            family is null
                ? $$$"""{"resourceType":"Patient","id":"{{{servedId ?? id}}}","meta":{"versionId":"{{{version}}}"}}"""
                : $$$"""{"resourceType":"Patient","id":"{{{servedId ?? id}}}","meta":{"versionId":"{{{version}}}"},"name":[{"family":"{{{family}}}"}]}""",
            minutes: 0);

    /// <summary>A history entry that creates or updates <paramref name="resource"/>.</summary>
    public static string Upsert(string resource) =>
        new JsonObject
        {
            ["request"] = new JsonObject { ["method"] = "PUT", ["url"] = "Observation" },
            ["response"] = new JsonObject { ["status"] = "200" },
            ["resource"] = JsonNode.Parse(resource),
        }.ToJsonString();

    /// <summary>
    /// A history entry that deletes <paramref name="type"/>/<paramref name="id"/>, making version <paramref name="version"/>
    /// <paramref name="minutes"/> after <see cref="Updated"/>.
    /// </summary>
    public static string Delete(string type, string id, string version, int minutes = 1) =>
        new JsonObject
        {
            ["request"] = new JsonObject { ["method"] = "DELETE", ["url"] = $"{type}/{id}" },
            ["response"] = new JsonObject
            {
                ["status"] = "204",
                ["etag"] = $"W/\"{version}\"",
                ["lastModified"] = Instant(Updated.AddMinutes(minutes)),
            },
        }.ToJsonString();

    public void Dispose()
    {
        Metrics.Dispose();
        Integration.Dispose();
    }

    private static string WithLastUpdated(string resource, int minutes)
    {
        JsonObject json = JsonNode.Parse(resource)!.AsObject();
        JsonObject meta = json["meta"]?.AsObject() ?? new JsonObject();
        json.Remove("meta");
        meta["lastUpdated"] = Instant(Updated.AddMinutes(minutes));
        json["meta"] = meta;
        return json.ToJsonString();
    }

    private static string Instant(DateTimeOffset instant) => instant.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // A history entry's instant: its resource's meta.lastUpdated, or a deletion's response.lastModified.
    private static DateTimeOffset EntryInstant(string entry)
    {
        JsonNode json = JsonNode.Parse(entry)!;
        string instant = (json["resource"]?["meta"]?["lastUpdated"] ?? json["response"]!["lastModified"])!.GetValue<string>();
        return DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture);
    }

    private FhirSyncSettings SyncSettings() => FhirSyncTestSettings.Settings(Integration.Settings, Options);

    /// <summary>
    /// The committer the handler uses, over the harness with the given stores in place of the in-memory store's: for a test
    /// of one of its answers (<see cref="FhirSourceCommitter.DeleteAsync"/>, say) without a run around it.
    /// </summary>
    public FhirSourceCommitter Committer(
        IOpenEhrUnitOfWork? unitOfWork = null, IIngestionStore? ingestion = null, IVersionedObjectStore? versionedObjects = null)
    {
        var options = new OpenEhrApplicationOptions();
        return new FhirSourceCommitter(
            Integration.Settings,
            Integration.Transformer,
            Time,
            Store,
            ingestion ?? Store,
            Store,
            Store,
            versionedObjects ?? Store,
            unitOfWork ?? Store,
            new ConfiguredSystemIdProvider(options),
            options,
            new TemplateCatalog(Store, options),
            new TenantCodeMembershipRegistry());
    }
}
