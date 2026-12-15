// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// The FHIR integration over one <see cref="InMemoryOpenEhrStore"/> and a bootstrap folder in a fresh temporary
/// directory, deleted on <see cref="Dispose"/>. <see cref="Tenant"/> is configured; <see cref="Unconfigured"/> is not.
/// <see cref="CopyBloodPressure"/> lays out the vendored blood pressure OPT and ported mappings as a tenant's
/// bootstrap folder.
/// </summary>
public sealed class FhirIntegrationHarness : IDisposable
{
    public const string SourceBaseUrl = "https://fhir.example.org/r4";
    public const string BloodPressureTemplateId = "Blood Pressure";
    public const string BloodPressureOptFile = "Blood Pressure.opt";

    public static readonly TenantId Tenant = new(3);
    public static readonly TenantId Unconfigured = new(5);

    private static readonly string FixtureFolder = Path.Combine(AppContext.BaseDirectory, "fhirconnect", "blood_pressure");

    public FhirIntegrationHarness(bool withBootstrapPath = true)
    {
        Root = Path.Combine(Path.GetTempPath(), "ignixa-openehr-p22-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        var options = new FhirIntegrationOptions { BootstrapPath = withBootstrapPath ? Root : null };
        options.Tenants.Add(new FhirIntegrationTenantOptions
        {
            TenantId = Tenant.Value,
            SourceBaseUrl = SourceBaseUrl,
            ComposerName = "Integration composer",
            Language = "de",
            Territory = "DE",
            Setting = "228",
        });
        Settings = new FhirIntegrationSettings(options);
        Store = new InMemoryOpenEhrStore();
        Time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 15, 4, 5, 6, 789, TimeSpan.Zero));
        var applicationOptions = new OpenEhrApplicationOptions();
        Upload = new UploadTemplateHandler(Store, Time, new TemplateCatalog(Store, applicationOptions), applicationOptions);
        Bootstrap = new BootstrapFhirConnectHandler(Settings, Store, Upload, Registry);
    }

    /// <summary>Gets the bootstrap path: a fresh temporary directory.</summary>
    public string Root { get; }

    public FhirIntegrationSettings Settings { get; }

    public InMemoryOpenEhrStore Store { get; }

    public ManualTimeProvider Time { get; }

    public UploadTemplateHandler Upload { get; }

    public FhirConnectEngineRegistry Registry { get; } = new();

    public BootstrapFhirConnectHandler Bootstrap { get; }

    /// <summary>Gets the text of the vendored blood pressure OPT, as the bootstrap reads it.</summary>
    public static string BloodPressureOptText => File.ReadAllText(Path.Combine(FixtureFolder, "templates", BloodPressureOptFile));

    /// <summary>Gets the folder of <paramref name="tenantId"/> under the bootstrap path.</summary>
    public string TenantFolder(TenantId tenantId) => Path.Combine(Root, tenantId.Value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Lays out the vendored blood pressure OPT and its ported mappings as the bootstrap folder of <paramref name="tenantId"/>.</summary>
    public void CopyBloodPressure(TenantId tenantId)
    {
        foreach (string folder in (string[])["templates", "mappings"])
        {
            string target = Path.Combine(TenantFolder(tenantId), folder);
            Directory.CreateDirectory(target);
            foreach (string file in Directory.EnumerateFiles(Path.Combine(FixtureFolder, folder)))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            }
        }
    }

    /// <summary>Writes <paramref name="text"/> as UTF-8 to <paramref name="relativePath"/> under the folder of <paramref name="tenantId"/>.</summary>
    public void Write(TenantId tenantId, string relativePath, string text)
    {
        string path = Path.Combine(TenantFolder(tenantId), relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapAsync(TenantId tenantId) =>
        Bootstrap.HandleAsync(new BootstrapFhirConnectCommand(tenantId), CancellationToken.None);

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
