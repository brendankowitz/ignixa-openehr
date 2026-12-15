// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using Ignixa.OpenEhr.Application.FhirIntegration;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// A FHIR integration bootstrap folder in a fresh temporary directory (deleted on <see cref="Dispose"/>) holding the
/// vendored blood pressure OPT and its ported mappings for each tenant <see cref="Configure"/> names, and the requests
/// of the FHIR Connect routes.
/// </summary>
internal sealed class FhirConnect : IDisposable
{
    public const string TemplateId = "Blood Pressure";
    public const string SourceBaseUrl = "https://fhir.example.org/r4";
    public const string FhirJson = "application/fhir+json";

    /// <summary>
    /// The coded R4 blood pressure Observation of the FHIR Connect engine's round-trip tests: panel 85354-9, systolic 125
    /// and diastolic 85 mm[Hg], with a time and a Patient subject, logical id <c>bp</c> and version id <c>2</c>.
    /// </summary>
    public const string BloodPressureObservation = """
        {"resourceType":"Observation","id":"bp","meta":{"versionId":"2"},"status":"final",
         "code":{"coding":[{"system":"http://loinc.org","code":"85354-9","display":"Blood pressure panel with all children optional"}],"text":"Blood pressure"},
         "subject":{"reference":"Patient/p1"},
         "effectiveDateTime":"2024-05-01T09:30:00+02:00",
         "component":[
          {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}},
          {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]}
        """;

    private static readonly string FixtureFolder = Path.Combine(AppContext.BaseDirectory, "fhirconnect", "blood_pressure");

    public string Root { get; } = Directory.CreateTempSubdirectory("ignixa-openehr-p23-api-").FullName;

    public static byte[] BloodPressure => Encoding.UTF8.GetBytes(BloodPressureObservation);

    public static string ToOpenEhr(int tenant = 1, string? templateId = TemplateId) => Operation(tenant, "toopenehr", templateId);

    public static string Commit(int tenant = 1, string? templateId = TemplateId) => Operation(tenant, "commit", templateId);

    public static string ToFhir(int tenant = 1) => Operation(tenant, "tofhir", templateId: null);

    /// <summary>The IG Parameters of a <c>$tofhir</c> request, from (name, value JSON) pairs, the value JSON written as given.</summary>
    public static byte[] Parameters(params (string Name, string ValueJson)[] parameters) =>
        Encoding.UTF8.GetBytes(
            "{\"resourceType\":\"Parameters\",\"parameter\":[" +
            string.Join(",", parameters.Select(p => $"{{\"name\":\"{p.Name}\",{p.ValueJson}}}")) +
            "]}");

    /// <summary>A <c>valueString</c> member holding <paramref name="value"/>, JSON-escaped.</summary>
    public static string ValueString(string value) => "\"valueString\":" + System.Text.Json.JsonSerializer.Serialize(value);

    /// <summary>
    /// The requests a <see cref="RecordingMediator"/> recorded for the routes: without the
    /// <see cref="BootstrapFhirConnectCommand"/> the host sends for each configured tenant when it starts.
    /// </summary>
    public static IReadOnlyList<object> Sent(ConcurrentQueue<object> requests) => [.. requests.Where(request => request is not BootstrapFhirConnectCommand)];

    /// <summary>
    /// Sends <paramref name="body"/> to <paramref name="uri"/> with the content type exactly as given (none when null) and
    /// each header unvalidated; the caller owns the response.
    /// </summary>
    public static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string uri, byte[] body, string? contentType = FhirJson, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(body) };
        if (contentType is not null)
        {
            request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType).ShouldBeTrue();
        }

        foreach ((string name, string value) in headers)
        {
            if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Authorization = AuthenticationHeaderValue.Parse(value);
            }
            else
            {
                request.Headers.TryAddWithoutValidation(name, value).ShouldBeTrue();
            }
        }

        return await client.SendAsync(request);
    }

    /// <summary>
    /// Lays out the blood pressure slice as the bootstrap folder of each of <paramref name="tenantIds"/> and configures
    /// them as FHIR integration tenants over this folder.
    /// </summary>
    public OpenEhrFactory Configure(OpenEhrFactory factory, params int[] tenantIds)
    {
        factory.WithSetting("OpenEhr:FhirIntegration:BootstrapPath", Root);
        for (int index = 0; index < tenantIds.Length; index++)
        {
            CopyBloodPressure(tenantIds[index]);
            string prefix = string.Create(CultureInfo.InvariantCulture, $"OpenEhr:FhirIntegration:Tenants:{index}");
            factory.WithSetting($"{prefix}:TenantId", tenantIds[index].ToString(CultureInfo.InvariantCulture))
                .WithSetting($"{prefix}:SourceBaseUrl", SourceBaseUrl);
        }

        return factory;
    }

    public string TenantFolder(int tenantId) => Path.Combine(Root, tenantId.ToString(CultureInfo.InvariantCulture));

    public void Dispose() => Directory.Delete(Root, recursive: true);

    private static string Operation(int tenant, string operation, string? templateId) =>
        string.Create(CultureInfo.InvariantCulture, $"/tenant/{tenant}/fhir-connect/${operation}")
        + (templateId is null ? string.Empty : $"?templateId={Uri.EscapeDataString(templateId)}");

    private void CopyBloodPressure(int tenantId)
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
}
