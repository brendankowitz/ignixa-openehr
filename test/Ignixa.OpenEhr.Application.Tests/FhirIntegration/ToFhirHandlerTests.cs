// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 9: <see cref="ToFhirHandler"/> converts an inline COMPOSITION, or one stored in the tenant read by the rules of
/// the composition read, with the tenant's real FHIR Connect engine (the vendored blood pressure slice), giving each
/// top-level resource the deterministic id and <c>urn:uuid</c> fullUrl of <see cref="DeterministicFhirResourceIds"/> when
/// the COMPOSITION has a uid.
/// The parameter checks, the configuration, the template and the read's problems are fixed-text problems.
/// </summary>
public sealed partial class ToFhirHandlerTests : IAsyncLifetime, IDisposable
{
    private const string Marker = "Zq7Secret";
    private const string SourceRequired = "Give either the composition parameter, or both the ehr_id and uid parameters.";
    private const string NotCanonical = "The composition parameter is not canonical JSON for a COMPOSITION.";
    private const string UnknownTemplate = "The templateId is not a template this tenant's FHIR Connect mappings convert to.";
    private const int MaxCompositionBytes = 8 * 1024 * 1024;

    private readonly FhirIntegrationHarness _harness = new();
    private readonly ToFhirHandler _handler;
    private Composition _bloodPressure = new();

    public ToFhirHandlerTests()
    {
        _handler = new ToFhirHandler(_harness.Registry, _harness.Store, _harness.Store);
    }

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
        _harness.Settings.TryGetTenant(Tenant, out FhirIntegrationTenant? tenant).ShouldBeTrue();
        FhirToOpenEhrOutcome outcome = await _harness.Transformer.TransformAsync(
            Tenant, Utf8(BloodPressureObservation), FhirVersion.R4, BloodPressureTemplateId,
            tenant.CreateConstructionContext(BloodPressureTemplateId, _harness.Time.GetUtcNow()), CancellationToken.None);
        _bloodPressure = outcome.ShouldBeOfType<FhirToOpenEhrOutcome.Transformed>().Result.Value.ShouldNotBeNull();
        _bloodPressure.Uid.ShouldBeNull();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAPatientParameter_WhenConverting_ThenInvalidBeforeAnythingElse()
    {
        OpenEhrResult<ToFhirView> result = await HandleAsync(new ToFhirQuery(Unconfigured, null, null, null, PatientSupplied: true));

        Errors(result).ShouldBe(["The patient parameter is not supported."]);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task GivenNotExactlyOneSource_WhenConverting_ThenInvalid(bool composition, bool ehrId, bool uid)
    {
        var query = new ToFhirQuery(
            Tenant, composition ? Json(_bloodPressure) : null, ehrId ? Guid.NewGuid() : null, uid ? Guid.NewGuid().ToString() : null, PatientSupplied: false);

        Errors(await HandleAsync(query)).ShouldBe([SourceRequired]);
    }

    [Fact]
    public async Task GivenATenantWithoutAnEngine_WhenConverting_ThenNotSupported()
    {
        OpenEhrResult<ToFhirView> result = await HandleAsync(Inline(Unconfigured, Json(_bloodPressure)));

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotSupported>().Message.ShouldBe("FHIR Connect is not configured for this tenant.");
    }

    [Fact]
    public async Task GivenMalformedJson_WhenConverting_ThenInvalidWithThePositionAloneAndNoSubmittedText()
    {
        OpenEhrResult<ToFhirView> result = await HandleAsync(Inline(Tenant, "{\"_type\":\"COMPOSITION\",\"name\":" + Marker + "}"));

        string error = Errors(result).ShouldHaveSingleItem();
        error.ShouldBe("The composition parameter is not canonical JSON for a COMPOSITION (line 1, position 31).");
        error.ShouldNotContain(Marker);
    }

    [Fact]
    public async Task GivenJsonThatIsNotCanonicalForACompositionAndQuotesTheSubmission_WhenConverting_ThenInvalidWithTheFixedText()
    {
        OpenEhrResult<ToFhirView> result = await HandleAsync(
            Inline(Tenant, "{\"_type\":\"COMPOSITION\",\"" + Marker + "\":\"" + Marker + "\"}"));

        Errors(result).ShouldBe([NotCanonical]);
    }

    [Fact]
    public async Task GivenCanonicalJsonOfAnotherRmType_WhenConverting_ThenInvalid()
    {
        var status = new EhrStatus { ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1", Name = new DvText { Value = "EHR Status" } };

        Errors(await HandleAsync(Inline(Tenant, OpenEhrJson.Serialize(status)))).ShouldBe([NotCanonical]);
    }

    [Theory]
    [InlineData("ascii-at-limit", false)]
    [InlineData("ascii-over-limit", true)]
    [InlineData("multibyte-over-limit", true)]
    public async Task GivenAnInlineCompositionAroundTheSizeLimit_WhenConverting_ThenOnlyOneOverTheLimitInUtf8BytesIsTooLarge(string shape, bool tooLarge)
    {
        string json = shape switch
        {
            "ascii-at-limit" => new string(' ', MaxCompositionBytes),
            "ascii-over-limit" => new string(' ', MaxCompositionBytes + 1),

            // Fewer characters than the limit, but two UTF-8 bytes each.
            _ => new string('\u00e9', (MaxCompositionBytes / 2) + 1),
        };

        IReadOnlyList<string> errors = Errors(await HandleAsync(Inline(Tenant, json)));

        errors.ShouldHaveSingleItem().ShouldBe(tooLarge
            ? "The composition parameter is larger than 8388608 UTF-8 bytes."
            : "The composition parameter is not canonical JSON for a COMPOSITION (line 1, position 8388609).");
    }

    [Fact]
    public async Task GivenACompositionWithoutATemplateId_WhenConverting_ThenInvalid()
    {
        Composition composition = Copy(_bloodPressure);
        composition.ArchetypeDetails!.TemplateId = null;

        Errors(await HandleAsync(Inline(Tenant, Json(composition)))).ShouldBe(["The composition names no template (archetype_details.template_id)."]);
    }

    [Fact]
    public async Task GivenATemplateTheTenantsEngineDoesNotMapTo_WhenConverting_ThenInvalidAsForToOpenEhr()
    {
        Composition composition = Copy(_bloodPressure);
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = "blood pressure" };

        Errors(await HandleAsync(Inline(Tenant, Json(composition)))).ShouldBe([UnknownTemplate]);
    }

    [Fact]
    public async Task GivenAnInlineCompositionWithoutUid_WhenConverting_ThenTheBundleHasItsResourcesWithoutIdsOrFullUrls()
    {
        ToFhirView view = (await HandleAsync(Inline(Tenant, Json(_bloodPressure)))).Value;

        JsonObject[] resources = Resources(view);
        resources.ShouldNotBeEmpty();
        resources.ShouldAllBe(resource => resource["id"] == null);
        resources.Select(resource => (string?)resource["resourceType"]).ShouldContain("Observation");
        Entries(view).ShouldAllBe(entry => !entry.ContainsKey("fullUrl"));
    }

    [Fact]
    public async Task GivenAStoredComposition_WhenConvertingTwice_ThenEveryEntryHasTheSameDistinctVersion8UrnUuidFullUrl()
    {
        (Guid ehrId, VersionView stored) = await StoreBloodPressureAsync();

        string[] first = FullUrls((await HandleAsync(Stored(ehrId, stored.Uid.ObjectIdPart))).Value);
        string[] second = FullUrls((await HandleAsync(Stored(ehrId, stored.Uid.ToString()))).Value);

        first.ShouldNotBeEmpty();
        first.ShouldAllBe(fullUrl => UrnUuid().IsMatch(fullUrl) && fullUrl[23] == '8' && "89ab".Contains(fullUrl[28]));
        first.Distinct().Count().ShouldBe(first.Length);
        second.ShouldBe(first);
    }

    [Fact]
    public async Task GivenAStoredComposition_WhenTheBundleIsWritten_ThenEveryResourceEntryHasAFullUrlAndOnlyTheOutcomeEntryHasNone()
    {
        (Guid ehrId, VersionView stored) = await StoreBloodPressureAsync();
        ToFhirView view = (await HandleAsync(Stored(ehrId, stored.Uid.ObjectIdPart))).Value;

        JsonArray entries = JsonNode.Parse(FhirConnectBundleJsonTests.Write(view))!["entry"]!.AsArray();

        int resources = view.Issues.Count > 0 ? entries.Count - 1 : entries.Count;
        resources.ShouldBeGreaterThan(0);
        entries.Take(resources).ShouldAllBe(entry => UrnUuid().IsMatch((string)entry!["fullUrl"]!));
        entries.Skip(resources).ShouldAllBe(entry => (string?)entry!["resource"]!["resourceType"] == "OperationOutcome" && entry["fullUrl"] == null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAMappingThatReferencesAnotherEntry_WhenConvertingAnIdentifiedComposition_ThenTheReferenceResolvesThroughItsFullUrlOrTypeAndId(bool byFullUrl)
    {
        Composition composition = Copy(_bloodPressure);
        composition.Uid = new ObjectVersionId { Value = "8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1" };
        JsonObject patientEntry = Entries(await ConvertWithPatientReferenceAsync(composition, "urn:uuid:00000000-0000-8000-8000-000000000000"))[0];
        string target = byFullUrl
            ? (string)patientEntry["fullUrl"]!
            : "Patient/" + (string)patientEntry["resource"]!["id"]!;

        ToFhirView resolved = await ConvertWithPatientReferenceAsync(composition, target);
        ToFhirView withheld = await ConvertWithPatientReferenceAsync(composition, target, withholdPatient: true);

        // Published: the Patient entry carries the identity the reference names, and the reference is kept.
        Entries(resolved).Select(entry => (string?)entry["resource"]!["resourceType"]).ShouldBe(["Patient", "Observation"]);
        Entries(resolved)[0].ToJsonString().ShouldBe(patientEntry.ToJsonString());
        UrnUuid().IsMatch((string)patientEntry["fullUrl"]!).ShouldBeTrue();
        UrnUuid().IsMatch((string)Entries(resolved)[1]["fullUrl"]!).ShouldBeTrue();
        ((string?)Resources(resolved)[1]["subject"]!["reference"]).ShouldBe(target);
        resolved.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.UnresolvedReference);

        // Withheld: the engine resolves the reference to the omitted Patient by that identity and removes it.
        Resources(withheld).ShouldHaveSingleItem()["subject"].ShouldBeNull();
        withheld.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnresolvedReference);
    }

    [Fact]
    public async Task GivenAStoredComposition_WhenConvertingByItsVersionedObjectUidTwice_ThenTheResourcesHaveTheSameValidDeterministicIds()
    {
        (Guid ehrId, VersionView stored) = await StoreBloodPressureAsync();

        string[] first = Ids((await HandleAsync(Stored(ehrId, stored.Uid.ObjectIdPart))).Value);
        string[] second = Ids((await HandleAsync(Stored(ehrId, stored.Uid.ObjectIdPart))).Value);

        first.ShouldNotBeEmpty();
        first.ShouldAllBe(id => FhirId().IsMatch(id) && id.Length == 52);
        first.Distinct().Count().ShouldBe(first.Length);
        second.ShouldBe(first);
    }

    [Fact]
    public async Task GivenAStoredComposition_WhenConvertingByItsVersionUidOrInlineWithItsUid_ThenTheIdsAreThoseOfItsVersionedObjectUid()
    {
        (Guid ehrId, VersionView stored) = await StoreBloodPressureAsync();
        string[] byObjectUid = Ids((await HandleAsync(Stored(ehrId, stored.Uid.ObjectIdPart))).Value);

        string[] byVersionUid = Ids((await HandleAsync(Stored(ehrId, stored.Uid.ToString()))).Value);
        string[] inline = Ids((await HandleAsync(Inline(Tenant, Json(stored.Data.ShouldBeOfType<Composition>())))).Value);

        byVersionUid.ShouldBe(byObjectUid);
        inline.ShouldBe(byObjectUid);
    }

    [Fact]
    public async Task GivenTwoStoredCompositions_WhenConvertingEach_ThenTheirIdsDiffer()
    {
        (Guid ehrId, VersionView first) = await StoreBloodPressureAsync();
        VersionView second = await CreateCompositionAsync(ehrId);

        string[] firstIds = Ids((await HandleAsync(Stored(ehrId, first.Uid.ObjectIdPart))).Value);
        string[] secondIds = Ids((await HandleAsync(Stored(ehrId, second.Uid.ObjectIdPart))).Value);

        secondIds.Length.ShouldBe(firstIds.Length);
        secondIds.Intersect(firstIds).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAStoredComposition_WhenConverted_ThenTheWrittenBundleIsTheEnginesWithItsOutcomeEntry()
    {
        (Guid ehrId, VersionView stored) = await StoreBloodPressureAsync();
        ToFhirView view = (await HandleAsync(Stored(ehrId, stored.Uid.ObjectIdPart))).Value;

        JsonObject written = JsonNode.Parse(FhirConnectBundleJsonTests.Write(view))!.AsObject();

        ((string?)written["resourceType"]).ShouldBe("Bundle");
        ((string?)written["type"]).ShouldBe("collection");
        JsonArray entries = written["entry"]!.AsArray();
        int resources = view.Bundle.ShouldNotBeNull()["entry"]!.AsArray().Count;
        entries.Count.ShouldBe(view.Issues.Count > 0 ? resources + 1 : resources);
    }

    [Fact]
    public async Task GivenAMappingNamedWithAPrivateMarker_WhenItsIssueIsWritten_ThenTheMarkerIsNotInTheBundle()
    {
        using var harness = new FhirIntegrationHarness();
        await harness.CopyBloodPressureWithPrivateMarkerAsync(Tenant, Marker);
        (await harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
        var handler = new ToFhirHandler(harness.Registry, harness.Store, harness.Store);

        ToFhirView view = (await handler.HandleAsync(Inline(Tenant, Json(_bloodPressure)), CancellationToken.None)).Value;

        view.Issues.ShouldContain(issue => issue.Message.Contains(Marker, StringComparison.Ordinal));
        FhirConnectBundleJsonTests.Write(view).ShouldNotContain(Marker);
    }

    [Fact]
    public async Task GivenAnEhrOfAnotherTenant_WhenConvertingAStoredComposition_ThenEhrNotFound()
    {
        EhrView other = await CreateEhrAsync(Unconfigured);

        OpenEhrResult<ToFhirView> result = await HandleAsync(Stored(other.EhrId, Guid.NewGuid().ToString()));

        result.Problem.ShouldBeOfType<OpenEhrProblem.EhrNotFound>().EhrId.ShouldBe(other.EhrId);
    }

    [Fact]
    public async Task GivenAUidTheEhrDoesNotHave_WhenConverting_ThenNotFound()
    {
        (Guid ehrId, _) = await StoreBloodPressureAsync();

        OpenEhrResult<ToFhirView> result = await HandleAsync(Stored(ehrId, Guid.NewGuid().ToString()));

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe("The EHR has no composition with this uid.");
    }

    [Theory]
    [InlineData("not-a-uid")]
    [InlineData("8849182C82AD4088A07F48EAD4180515")]
    [InlineData("not-a-uid::" + Marker)]
    public async Task GivenAMalformedUid_WhenConverting_ThenInvalidNamingTheUidParameterAlone(string uid)
    {
        (Guid ehrId, _) = await StoreBloodPressureAsync();

        Errors(await HandleAsync(Stored(ehrId, uid))).ShouldBe(
            ["The uid parameter is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID)."]);
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenConverting_ThenNotFound()
    {
        (Guid ehrId, VersionView stored) = await StoreBloodPressureAsync();
        var options = new OpenEhrApplicationOptions();
        var delete = new DeleteCompositionHandler(_harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time);
        (await delete.HandleAsync(new DeleteCompositionCommand(Tenant, ehrId, stored.Uid, AuditInput.Empty), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        OpenEhrResult<ToFhirView> result = await HandleAsync(Stored(ehrId, stored.Uid.ObjectIdPart));

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe("The composition with this uid is deleted.");
    }

    [Fact]
    public async Task GivenACanceledToken_WhenConverting_ThenItThrowsOperationCanceled()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => _handler.HandleAsync(Inline(Tenant, Json(_bloodPressure)), canceled.Token));
    }

    [GeneratedRegex(@"\A[A-Za-z0-9\-\.]{1,64}\z")]
    private static partial Regex FhirId();

    [GeneratedRegex(@"\Aurn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z")]
    private static partial Regex UrnUuid();

    /// <summary>
    /// Converts <paramref name="composition"/> with mappings of its template that write two entries: a Patient, then an
    /// Observation whose <c>subject.reference</c> is the literal <paramref name="reference"/>. With
    /// <paramref name="withholdPatient"/> the Patient also gets a security label the tenant does not carry, so the engine
    /// omits it.
    /// </summary>
    private static async Task<ToFhirView> ConvertWithPatientReferenceAsync(Composition composition, string reference, bool withholdPatient = false)
    {
        // Interpolated text is not unindented with the raw string around it, so these lines carry the YAML indentation.
        string withhold = withholdPatient ? "\n        - name: refused\n          with: { fhir: '$fhirRoot.meta.security', value: TEST }" : string.Empty;
        using var harness = new FhirIntegrationHarness();
        harness.Write(Tenant, Path.Combine("templates", BloodPressureOptFile), BloodPressureOptText);
        harness.Write(Tenant, Path.Combine("mappings", "referencing.context.yml"), """
            grammar: FHIRConnect/v1.0.0
            type: context
            metadata:
              name: "Referencing"
              version: 0.0.1
            spec:
              system: FHIR
              version: R4
            context:
              profile:
                url: "Bundle"
              template:
                id: "Blood Pressure"
              archetypes:
                - "openEHR-EHR-COMPOSITION.blood_pressure.v0"
              start: "openEHR-EHR-COMPOSITION.blood_pressure.v0"
            """);
        harness.Write(Tenant, Path.Combine("mappings", "referencing.model.yml"), $$"""
            grammar: FHIRConnect/v1.0.0
            type: model
            metadata:
              name: "openEHR-EHR-COMPOSITION.blood_pressure.v0"
              version: 0.0.1
            spec:
              system: FHIR
              version: R4
              openEhrConfig:
                archetype: "openEHR-EHR-COMPOSITION.blood_pressure.v0"
              fhirConfig:
                structureDefinition: http://hl7.org/fhir/StructureDefinition/Bundle
            mappings:
              - name: patient
                with: { fhir: '$resource.entry.resource' }
                reference:
                  resourceType: Patient
                  mappings:
                    - name: active
                      with: { fhir: '$fhirRoot.active', value: 'true' }{{withhold}}
              - name: observation
                with: { fhir: '$resource.entry.resource' }
                reference:
                  resourceType: Observation
                  mappings:
                    - name: status
                      with: { fhir: '$fhirRoot.status', value: final }
                    - name: subject
                      with: { fhir: '$fhirRoot.subject.reference', value: '{{reference}}' }
            """);
        (await harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
        var handler = new ToFhirHandler(harness.Registry, harness.Store, harness.Store);

        OpenEhrResult<ToFhirView> result = await handler.HandleAsync(Inline(Tenant, Json(composition)), CancellationToken.None);

        return result.Value;
    }

    private static ToFhirQuery Inline(TenantId tenantId, string json) => new(tenantId, json, null, null, PatientSupplied: false);

    private static ToFhirQuery Stored(Guid ehrId, string uid) => new(Tenant, null, ehrId, uid, PatientSupplied: false);

    private static string Json(Composition composition) => OpenEhrJson.Serialize(composition);

    private static Composition Copy(Composition composition) => OpenEhrJson.Deserialize<Composition>(Json(composition));

    private static IReadOnlyList<string> Errors(OpenEhrResult<ToFhirView> result) =>
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;

    private static JsonObject[] Resources(ToFhirView view) =>
        [.. Entries(view).Select(entry => entry["resource"]!.AsObject())];

    private static JsonObject[] Entries(ToFhirView view) =>
        [.. view.Bundle.ShouldNotBeNull()["entry"]!.AsArray().Select(entry => entry!.AsObject())];

    private static string[] FullUrls(ToFhirView view) => [.. Entries(view).Select(entry => (string)entry["fullUrl"]!)];

    private static string[] Ids(ToFhirView view) => [.. Resources(view).Select(resource => (string)resource["id"]!)];

    private Task<OpenEhrResult<ToFhirView>> HandleAsync(ToFhirQuery query) => _handler.HandleAsync(query, CancellationToken.None);

    private async Task<(Guid EhrId, VersionView Stored)> StoreBloodPressureAsync()
    {
        EhrView ehr = await CreateEhrAsync(Tenant);
        return (ehr.EhrId, await CreateCompositionAsync(ehr.EhrId));
    }

    private async Task<EhrView> CreateEhrAsync(TenantId tenantId)
    {
        var options = new OpenEhrApplicationOptions();
        var create = new CreateEhrHandler(_harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time);
        return (await create.HandleAsync(new CreateEhrCommand(tenantId, null, AuditInput.Empty), CancellationToken.None)).Value;
    }

    private async Task<VersionView> CreateCompositionAsync(Guid ehrId)
    {
        var options = new OpenEhrApplicationOptions();
        var create = new CreateCompositionHandler(
            _harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time,
            new TemplateCatalog(_harness.Store, options), new TenantCodeMembershipRegistry());
        return (await create.HandleAsync(new CreateCompositionCommand(Tenant, ehrId, _bloodPressure, AuditInput.Empty), CancellationToken.None)).Value;
    }
}
