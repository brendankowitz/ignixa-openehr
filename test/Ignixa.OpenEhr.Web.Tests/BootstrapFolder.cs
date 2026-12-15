// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// A FHIR integration bootstrap folder in a fresh temporary directory, deleted on <see cref="Dispose"/>, and the settings
/// that configure tenants over it. <see cref="CopyBloodPressure"/> lays out the vendored blood pressure OPT and its
/// ported mappings as a tenant's folder.
/// </summary>
internal sealed class BootstrapFolder : IDisposable
{
    public const string SourceBaseUrl = "https://fhir.example.org/r4";
    public const string BloodPressureTemplateId = "Blood Pressure";

    private static readonly string FixtureFolder = Path.Combine(AppContext.BaseDirectory, "fhirconnect", "blood_pressure");

    public string Root { get; } = Directory.CreateTempSubdirectory("ignixa-openehr-p23-bootstrap-").FullName;

    /// <summary>
    /// Configures <paramref name="tenantIds"/> as FHIR integration tenants, with this folder as the bootstrap path unless
    /// told otherwise, and as the tenants the host serves (MultiTenant), since the FHIR integration accepts only served
    /// tenants.
    /// </summary>
    public WebFactory Configure(WebFactory factory, bool withBootstrapPath, params int[] tenantIds) =>
        ConfigureFhirIntegration(Serve(factory, tenantIds), withBootstrapPath, tenantIds);

    /// <summary>Configures <paramref name="tenantIds"/> as FHIR integration tenants only, leaving tenancy as it is.</summary>
    public WebFactory ConfigureFhirIntegration(WebFactory factory, bool withBootstrapPath, params int[] tenantIds)
    {
        if (withBootstrapPath)
        {
            factory.WithSetting("OpenEhr:FhirIntegration:BootstrapPath", Root);
        }

        for (int index = 0; index < tenantIds.Length; index++)
        {
            string prefix = string.Create(CultureInfo.InvariantCulture, $"OpenEhr:FhirIntegration:Tenants:{index}");
            factory.WithSetting($"{prefix}:TenantId", tenantIds[index].ToString(CultureInfo.InvariantCulture))
                .WithSetting($"{prefix}:SourceBaseUrl", SourceBaseUrl);
        }

        return factory;
    }

    /// <summary>Makes the host serve exactly <paramref name="tenantIds"/> in MultiTenant mode.</summary>
    public static WebFactory Serve(WebFactory factory, params int[] tenantIds)
    {
        factory.WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant");
        for (int index = 0; index < tenantIds.Length; index++)
        {
            factory.WithSetting(
                string.Create(CultureInfo.InvariantCulture, $"OpenEhr:Tenancy:Tenants:{index}:TenantId"),
                tenantIds[index].ToString(CultureInfo.InvariantCulture));
        }

        return factory;
    }

    public string TenantFolder(int tenantId) => Path.Combine(Root, tenantId.ToString(CultureInfo.InvariantCulture));

    public void CopyBloodPressure(int tenantId)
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

    public void Write(int tenantId, string relativePath, string text)
    {
        string path = Path.Combine(TenantFolder(tenantId), relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
