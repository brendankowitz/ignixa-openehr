// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using NSubstitute;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 8: <see cref="BootstrapFhirConnectHandler"/> provisions a tenant's bootstrapped OPTs with the upload rules,
/// loads its mappings and installs one engine per tenant, keeping the installed engine when a reload fails.
/// </summary>
public sealed class BootstrapFhirConnectHandlerTests : IDisposable
{
    private const string Marker = "Zq7Secret";

    private readonly FhirIntegrationHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAStoreWithNoPendingReleaseRecovery_WhenItsPendingReleaseFails_ThenBootstrapPropagatesTheFailure()
    {
        _harness.CopyBloodPressure(Tenant);
        var store = Substitute.For<ITemplateStore, ITemplateLifecycle>();
        var lifecycle = (ITemplateLifecycle)store;
        var failure = new InvalidOperationException("The pending reservation could not be released.");
        lifecycle.ProvisionAsync(Tenant, Arg.Any<string>(), Arg.Any<IReadOnlyList<TemplateRecord>>(), Arg.Any<CancellationToken>())
            .Returns(call => _harness.Store.ProvisionAsync(Tenant, call.Arg<string>(), call.Arg<IReadOnlyList<TemplateRecord>>(), call.Arg<CancellationToken>()));
        lifecycle.ProtectAsync(Tenant, Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, TemplateRevision>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyDictionary<string, TemplateRevision>>().Count == 0
                && call.Arg<string>().StartsWith(BootstrapFhirConnectHandler.PendingOwnerPrefix, StringComparison.Ordinal)
                ? Task.FromException<TemplateProtectionResult>(failure)
                : _harness.Store.ProtectAsync(Tenant, call.Arg<string>(), call.Arg<IReadOnlyDictionary<string, TemplateRevision>>(), call.Arg<CancellationToken>()));

        var thrown = await Should.ThrowAsync<InvalidOperationException>(async () => await BootstrapOverAsync(store));

        thrown.ShouldBeSameAs(failure);
        _harness.Registry.TryGet(Tenant, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task GivenTheBloodPressureFolder_WhenBootstrapped_ThenTheTemplateIsProvisionedAndAnEngineMappingItIsRegistered()
    {
        _harness.CopyBloodPressure(Tenant);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Value.ShouldBe(new FhirConnectBootstrapView(
            EngineRegistered: true, TemplatesProvisioned: 1, TemplatesUnchanged: 0, MappingDocumentsLoaded: 3, MappableTemplates: 1, Warnings: 0));
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? engine).ShouldBeTrue();
        engine.TemplateIds.ShouldBe([BloodPressureTemplateId]);
        TemplateRecord? stored = await _harness.Store.GetAsync(Tenant, BloodPressureTemplateId, CancellationToken.None);
        stored.ShouldNotBeNull().OptXml.ShouldBe(BloodPressureOptText);
    }

    [Fact]
    public async Task GivenABootstrappedTenant_WhenBootstrappedAgainUnchanged_ThenNothingIsProvisionedAndAFreshEngineIsRegistered()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? first).ShouldBeTrue();

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Value.ShouldBe(new FhirConnectBootstrapView(
            EngineRegistered: true, TemplatesProvisioned: 0, TemplatesUnchanged: 1, MappingDocumentsLoaded: 3, MappableTemplates: 1, Warnings: 0));
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? second).ShouldBeTrue();
        second.ShouldNotBeSameAs(first);
        (await _harness.Store.ListSummariesAsync(Tenant, CancellationToken.None)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task GivenABootstrappedTenantWhoseOptTextChanged_WhenReloaded_ThenInvalidNamingTheFileAndTheOldEngineIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        _harness.Write(Tenant, "templates/" + BloodPressureOptFile, BloodPressureOptText + $"<!-- {Marker} -->");

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["The OPT file templates/Blood Pressure.opt differs from the tenant's stored template with its template id."]);
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
        (await _harness.Store.GetAsync(Tenant, BloodPressureTemplateId, CancellationToken.None))!.OptXml.ShouldBe(BloodPressureOptText);
    }

    [Fact]
    public async Task GivenABootstrappedTenantWithABrokenMappingFile_WhenReloaded_ThenInvalidWithItsPositionOnlyAndTheOldEngineIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        _harness.Write(Tenant, "mappings/nested/broken.yml", $"grammar: FHIRConnect/v1.0.0\ntype: model\n  {Marker}: [unclosed\n");

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.ShouldBe(["The mapping file mappings/nested/broken.yml is rejected (line 3, column 12)."]);
        errors.ShouldAllBe(error => !error.Contains(Marker) && !error.Contains("unclosed") && !error.Contains("grammar"));
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
    }

    [Fact]
    public async Task GivenAFileThatIsNotAnOpt_WhenBootstrapped_ThenInvalidNamingTheFileAndPositionAndNothingIsProvisioned()
    {
        _harness.CopyBloodPressure(Tenant);
        _harness.Write(Tenant, "templates/a-broken.opt", $"<template><{Marker}></template>");

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The OPT file templates/a-broken.opt is refused: The template is not a valid OPT 1.4 document (line 1, position 24)."]);
        (await _harness.Store.ListSummariesAsync(Tenant, CancellationToken.None)).ShouldBeEmpty();
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenATemplateUploadedAsTextWithoutAByteOrderMark_WhenBootstrappedFromTheSameFileWithOne_ThenItIsUnchanged()
    {
        // What TemplateXmlEncoding gives the upload handler for these bytes over HTTP: the text after one UTF-8 mark.
        (await _harness.Upload.HandleAsync(new UploadTemplateCommand(Tenant, BloodPressureOptText), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        _harness.CopyBloodPressure(Tenant);
        await WriteOptWithByteOrderMarksAsync(1);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Value.ShouldBe(new FhirConnectBootstrapView(
            EngineRegistered: true, TemplatesProvisioned: 0, TemplatesUnchanged: 1, MappingDocumentsLoaded: 3, MappableTemplates: 1, Warnings: 0));
        (await _harness.Store.GetAsync(Tenant, BloodPressureTemplateId, CancellationToken.None))!.OptXml.ShouldBe(BloodPressureOptText);
    }

    [Fact]
    public async Task GivenATemplateUploadedAsTextWithoutAByteOrderMark_WhenBootstrappedFromTheSameFileWithTwo_ThenOnlyOneIsStrippedAndItDiffers()
    {
        (await _harness.Upload.HandleAsync(new UploadTemplateCommand(Tenant, BloodPressureOptText), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        _harness.CopyBloodPressure(Tenant);
        await WriteOptWithByteOrderMarksAsync(2);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["The OPT file templates/Blood Pressure.opt differs from the tenant's stored template with its template id."]);
        (await _harness.Store.GetAsync(Tenant, BloodPressureTemplateId, CancellationToken.None))!.OptXml.ShouldBe(BloodPressureOptText);
    }

    [Fact]
    public async Task GivenTwoOptFilesWithOneTemplateIdButDifferentText_WhenBootstrapped_ThenInvalidNamingBothFiles()
    {
        _harness.CopyBloodPressure(Tenant);
        _harness.Write(Tenant, "templates/copy.opt", BloodPressureOptText + "<!-- other -->");

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The OPT file templates/copy.opt has the template id of templates/Blood Pressure.opt with different text."]);
        (await _harness.Store.ListSummariesAsync(Tenant, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAValidOptAndOneThatParsesButUploadRefuses_WhenBootstrapped_ThenInvalidAndNeitherIsStored()
    {
        _harness.CopyBloodPressure(Tenant);
        string text = BloodPressureOptText;
        int templateId = text.IndexOf("Blood Pressure", text.IndexOf("<template_id>", StringComparison.Ordinal), StringComparison.Ordinal);
        _harness.Write(Tenant, "templates/z-slashed.opt", string.Concat(text.AsSpan(0, templateId), "Blood/Pressure", text.AsSpan(templateId + "Blood Pressure".Length)));

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The OPT file templates/z-slashed.opt is refused: The template id cannot be used as a single URL path segment."]);
        (await _harness.Store.ListSummariesAsync(Tenant, CancellationToken.None)).ShouldBeEmpty();
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenMoreOptFilesThanTheBound_WhenBootstrapped_ThenInvalidWithoutReadingThem()
    {
        _harness.CopyBloodPressure(Tenant);
        for (int i = 0; i < 1_000; i++)
        {
            _harness.Write(Tenant, $"templates/extra-{i:D4}.opt", string.Empty);
        }

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The tenant's templates folder holds more than 1000 OPT files."]);
    }

    [Theory]
    [InlineData("templates")]
    [InlineData("mappings")]
    public async Task GivenATenantFolderWithoutASubfolder_WhenBootstrapped_ThenInvalidNamingIt(string missing)
    {
        _harness.CopyBloodPressure(Tenant);
        Directory.Delete(Path.Combine(_harness.TenantFolder(Tenant), missing), recursive: true);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe([$"The tenant's bootstrap folder has no {missing} folder."]);
    }

    [Fact]
    public async Task GivenATenantWithoutABootstrapFolder_WhenBootstrapped_ThenItHasNoEngine()
    {
        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Value.ShouldBe(FhirConnectBootstrapView.NoEngine);
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenABootstrappedTenantWhoseFolderWasRemoved_WhenReloaded_ThenItHasNoEngine()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        Directory.Delete(_harness.TenantFolder(Tenant), recursive: true);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Value.ShouldBe(FhirConnectBootstrapView.NoEngine);
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenNoBootstrapPath_WhenBootstrapped_ThenTheTenantHasNoEngine()
    {
        using var harness = new FhirIntegrationHarness(withBootstrapPath: false);
        harness.CopyBloodPressure(Tenant);

        OpenEhrResult<FhirConnectBootstrapView> result = await harness.BootstrapAsync(Tenant);

        result.Value.ShouldBe(FhirConnectBootstrapView.NoEngine);
        harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenABootstrappedTenantWhoseFolderWasReplacedByAFile_WhenReloaded_ThenInvalidAndTheOldEngineIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        Directory.Delete(_harness.TenantFolder(Tenant), recursive: true);
        await File.WriteAllTextAsync(_harness.TenantFolder(Tenant), Marker);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The tenant's bootstrap folder is not a folder."]);
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
    }

    [Theory]
    [InlineData(nameof(UnauthorizedAccessException))]
    [InlineData(nameof(IOException))]
    public async Task GivenABootstrappedTenantWhoseFolderCannotBeInspected_WhenReloaded_ThenInvalidAndTheOldEngineIsKept(string failure)
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();

        // Whether the tenant folder exists cannot be told (access denied, an I/O error): Directory.Exists would say false.
        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapProbingAsync(path =>
            IsTenantFolder(path) ? throw ProbeFailure(failure, path) : BootstrapFhirConnectHandler.AttributesOrAbsent(path));

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.ShouldBe(["The FHIR integration bootstrap folders cannot be read."]);
        errors.ShouldAllBe(error => !error.Contains(_harness.Root) && !error.Contains(Marker));
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
    }

    [Fact]
    public async Task GivenABootstrapPathRemovedAfterItsExistenceCheck_WhenReloaded_ThenInvalidAndTheOldEngineIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();

        // The bootstrap path passes its existence check and is gone by the time the tenant folder is probed: nothing is
        // there any more, neither the tenant folder nor the bootstrap path.
        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapProbingAsync(_ => null);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The FHIR integration bootstrap path does not exist."]);
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
    }

    [Theory]
    [InlineData(nameof(UnauthorizedAccessException))]
    [InlineData(nameof(IOException))]
    public async Task GivenAnAbsentTenantFolderWhoseBootstrapPathCannotBeInspectedAgain_WhenReloaded_ThenInvalidAndTheOldEngineIsKept(string failure)
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapProbingAsync(path =>
            IsTenantFolder(path) ? null : throw ProbeFailure(failure, path));

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.ShouldBe(["The FHIR integration bootstrap folders cannot be read."]);
        errors.ShouldAllBe(error => !error.Contains(_harness.Root) && !error.Contains(Marker));
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
    }

    [Fact]
    public async Task GivenAnAbsentTenantFolderThatIsStillAbsentAfterTheBootstrapPathRecheck_WhenReloaded_ThenItHasNoEngine()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();

        int tenantProbes = 0;
        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapProbingAsync(path =>
        {
            if (!IsTenantFolder(path))
            {
                return BootstrapFhirConnectHandler.AttributesOrAbsent(path);
            }

            tenantProbes++;
            return null;
        });

        result.Value.ShouldBe(FhirConnectBootstrapView.NoEngine);
        tenantProbes.ShouldBe(2);
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAnAbsentTenantFolderThatAppearsAfterTheBootstrapPathRecheck_WhenReloaded_ThenInvalidAndTheOldEngineIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();

        // The tree is replaced between the probes: the root, probed again after the first tenant miss, is a normal
        // folder, and the tenant folder it now holds is there when probed once more.
        int tenantProbes = 0;
        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapProbingAsync(path =>
        {
            if (!IsTenantFolder(path))
            {
                return BootstrapFhirConnectHandler.AttributesOrAbsent(path);
            }

            return ++tenantProbes == 1 ? null : FileAttributes.Directory;
        });

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The FHIR integration bootstrap folders changed during the reload; retry it."]);
        tenantProbes.ShouldBe(2);
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
    }

    [Fact]
    public async Task GivenABootstrapPathThatDoesNotExist_WhenBootstrapped_ThenInvalid()
    {
        Directory.Delete(_harness.Root, recursive: true);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Tenant);

        Directory.CreateDirectory(_harness.Root);
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The FHIR integration bootstrap path does not exist."]);
    }

    [Fact]
    public async Task GivenABootstrapPathThatIsALink_WhenBootstrapped_ThenInvalidAndNothingIsProvisioned()
    {
        using var harness = new FhirIntegrationHarness(bootstrapPathIsLink: true);
        harness.CopyBloodPressure(Tenant);

        OpenEhrResult<FhirConnectBootstrapView> result = await harness.BootstrapAsync(Tenant);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The FHIR integration bootstrap path is a link, which bootstrap does not follow."]);
        (await harness.Store.ListSummariesAsync(Tenant, CancellationToken.None)).ShouldBeEmpty();
        harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenABootstrappedTenantWhoseOptCannotBeRead_WhenReloaded_ThenInvalidNamingItRelativelyAndTheOldEngineIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).IsSuccess.ShouldBeTrue();
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        string opt = Path.Combine(_harness.TenantFolder(Tenant), "templates", BloodPressureOptFile);

        OpenEhrResult<FhirConnectBootstrapView> result;
        using (new FileStream(opt, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await _harness.BootstrapAsync(Tenant);
        }

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;
        errors.ShouldBe(["The OPT file templates/Blood Pressure.opt cannot be read."]);
        errors.ShouldAllBe(error => !error.Contains(_harness.Root));
        _harness.Registry.TryGet(Tenant, out FhirConnectTenantEngine? kept).ShouldBeTrue();
        kept.ShouldBeSameAs(installed);
    }

    [Fact]
    public async Task GivenATenantTheIntegrationDoesNotServe_WhenBootstrapped_ThenNotSupported()
    {
        _harness.CopyBloodPressure(Unconfigured);

        OpenEhrResult<FhirConnectBootstrapView> result = await _harness.BootstrapAsync(Unconfigured);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("FHIR Connect is not configured for this tenant."));
        _harness.Registry.TryGet(Unconfigured, out _).ShouldBeFalse();
        (await _harness.Store.ListSummariesAsync(Unconfigured, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenACanceledToken_WhenBootstrapped_ThenCanceledBeforeAnythingIsProvisioned()
    {
        _harness.CopyBloodPressure(Tenant);

        await Should.ThrowAsync<OperationCanceledException>(() =>
            _harness.Bootstrap.HandleAsync(new BootstrapFhirConnectCommand(Tenant), new CancellationToken(canceled: true)));

        (await _harness.Store.ListSummariesAsync(Tenant, CancellationToken.None)).ShouldBeEmpty();
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    // Bootstrap provisions add-only even when the upload route opts in to replacement: a template that appears after
    // the comparison is compared again.
    [Fact]
    public async Task GivenTheSameTemplateStoredAfterTheComparison_WhenBootstrapped_ThenItCountsUnchangedNotProvisioned()
    {
        _harness.CopyBloodPressure(Tenant);
        TemplateRecord concurrent = Concurrent(BloodPressureOptText);

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapStoringAfterTheComparisonAsync(concurrent);

        result.Value.ShouldBe(new FhirConnectBootstrapView(
            EngineRegistered: true, TemplatesProvisioned: 0, TemplatesUnchanged: 1, MappingDocumentsLoaded: 3, MappableTemplates: 1, Warnings: 0));
        (await _harness.Store.GetAsync(Tenant, BloodPressureTemplateId, CancellationToken.None)).ShouldBe(concurrent);
    }

    [Fact]
    public async Task GivenOtherTextStoredUnderTheTemplateIdAfterTheComparison_WhenBootstrapped_ThenInvalidDiffersAndTheStoredTemplateIsKept()
    {
        _harness.CopyBloodPressure(Tenant);
        TemplateRecord concurrent = Concurrent(BloodPressureOptText + $"<!-- {Marker} -->");

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapStoringAfterTheComparisonAsync(concurrent);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["The OPT file templates/Blood Pressure.opt differs from the tenant's stored template with its template id."]);
        (await _harness.Store.GetAsync(Tenant, BloodPressureTemplateId, CancellationToken.None)).ShouldBe(concurrent);
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    // The comparison finds the id absent, another request then takes it, so the add-only upload fails; before bootstrap
    // reads it again that request's template is deleted, so the read finds none: bootstrap adds once more, and succeeds.
    [Fact]
    public async Task GivenTheTemplateDeletedBetweenTheFailedAddAndTheReread_WhenBootstrapped_ThenItIsAddedAgainOnceAndProvisioned()
    {
        _harness.CopyBloodPressure(Tenant);
        TemplateRecord concurrent = Concurrent(BloodPressureOptText + $"<!-- {Marker} -->");
        var store = new ScriptedReadsTemplateStore(
            _harness.Store,
            beforeRead: read => read == 2 ? DeleteAsync() : Task.CompletedTask,
            afterRead: read => read == 1 ? AddAsync(concurrent) : Task.CompletedTask);

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(store);

        result.Value.ShouldBe(new FhirConnectBootstrapView(
            EngineRegistered: true, TemplatesProvisioned: 1, TemplatesUnchanged: 0, MappingDocumentsLoaded: 3, MappableTemplates: 1, Warnings: 0));
        (await _harness.Store.GetAsync(Tenant, BloodPressureTemplateId, CancellationToken.None))!.OptXml.ShouldBe(BloodPressureOptText);
        store.Reads.ShouldBe(2);
    }

    // As above, but the id is taken again after every read that finds it gone, so the one retry fails too: a fixed
    // failure naming the file, never an exception, and the engine in place (none) is kept.
    [Fact]
    public async Task GivenTheTemplateIdTakenAndFreedAgainAroundEveryReread_WhenBootstrapped_ThenInvalidAfterOneRetryAndNothingThrows()
    {
        _harness.CopyBloodPressure(Tenant);
        TemplateRecord concurrent = Concurrent(BloodPressureOptText + $"<!-- {Marker} -->");
        var store = new ScriptedReadsTemplateStore(
            _harness.Store,
            beforeRead: read => read >= 2 ? DeleteAsync() : Task.CompletedTask,
            afterRead: _ => AddAsync(concurrent));

        OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapOverAsync(store);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["The OPT file templates/Blood Pressure.opt could not be provisioned: its template id was taken and freed again concurrently; retry the reload."]);
        store.Reads.ShouldBe(3);
        _harness.Registry.TryGet(Tenant, out _).ShouldBeFalse();
    }

    private TemplateRecord Concurrent(string optXml) =>
        new(BloodPressureTemplateId, optXml, "Blood Pressure", null, _harness.Time.GetUtcNow().AddMinutes(-1));

    private async Task AddAsync(TemplateRecord template) =>
        (await _harness.Store.AddAsync(Tenant, template, CancellationToken.None)).ShouldBeTrue();

    private async Task DeleteAsync() =>
        (await _harness.Store.DeleteAsync(Tenant, BloodPressureTemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();

    // Bootstraps the tenant through a handler whose store, right after the comparison read the template id (and found it
    // absent), has another request store concurrent under it.
    private Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapStoringAfterTheComparisonAsync(TemplateRecord concurrent) =>
        BootstrapOverAsync(new ScriptedReadsTemplateStore(
            _harness.Store, beforeRead: _ => Task.CompletedTask, afterRead: read => read == 1 ? AddAsync(concurrent) : Task.CompletedTask));

    // Bootstraps the tenant through a handler that reads templates from store (the upload writes to the harness's store).
    private Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapOverAsync(ITemplateStore store) =>
        new BootstrapFhirConnectHandler(_harness.Settings, store, _harness.Upload, _harness.Registry, new OpenEhrApplicationOptions(), _harness.Time)
            .HandleAsync(new BootstrapFhirConnectCommand(Tenant), CancellationToken.None);

    // Bootstraps the tenant through a handler over the harness's store and registry whose file system probe is
    // attributesOrAbsent (see BootstrapFhirConnectHandler.AttributesOrAbsent for its contract).
    private Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapProbingAsync(Func<string, FileAttributes?> attributesOrAbsent) =>
        new BootstrapFhirConnectHandler(_harness.Settings, _harness.Store, _harness.Upload, _harness.Registry, new OpenEhrApplicationOptions(), _harness.Time, attributesOrAbsent)
            .HandleAsync(new BootstrapFhirConnectCommand(Tenant), CancellationToken.None);

    private bool IsTenantFolder(string path) =>
        string.Equals(Path.GetFullPath(path), Path.GetFullPath(_harness.TenantFolder(Tenant)), StringComparison.Ordinal);

    // Rewrites the tenant's blood pressure OPT file as its text in UTF-8 after the given number of UTF-8 byte order marks.
    private Task WriteOptWithByteOrderMarksAsync(int marks) =>
        File.WriteAllBytesAsync(
            Path.Combine(_harness.TenantFolder(Tenant), "templates", BloodPressureOptFile),
            [.. Enumerable.Repeat<byte[]>([0xEF, 0xBB, 0xBF], marks).SelectMany(mark => mark), .. Encoding.UTF8.GetBytes(BloodPressureOptText)],
            CancellationToken.None);

    // A probe failure whose message names the absolute path and a marker, as a file system's can, so a test can tell
    // that the handler never echoes it.
    private static Exception ProbeFailure(string failure, string path) => failure switch
    {
        nameof(UnauthorizedAccessException) => new UnauthorizedAccessException($"Access to the path '{path}' is denied. {Marker}"),
        nameof(IOException) => new IOException($"The device at '{path}' is not ready. {Marker}"),
        _ => throw new ArgumentOutOfRangeException(nameof(failure)),
    };

    /// <summary>
    /// Delegates to another store, running a step (another request) before and after each template read, given the read's
    /// number (1 for the first): bootstrap's comparison is read 1, and each re-read after a failed add the next.
    /// </summary>
    private sealed class ScriptedReadsTemplateStore(ITemplateStore inner, Func<int, Task> beforeRead, Func<int, Task> afterRead) : ITemplateStore
    {
        private int _reads;

        public int Reads => _reads;

        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            inner.AddAsync(tenantId, templateRecord, cancellationToken);

        public async Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
        {
            int read = Interlocked.Increment(ref _reads);
            await beforeRead(read);
            TemplateRecord? record = await inner.GetAsync(tenantId, templateId, cancellationToken);
            await afterRead(read);
            return record;
        }

        public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListSummariesAsync(tenantId, cancellationToken);
    }
}
