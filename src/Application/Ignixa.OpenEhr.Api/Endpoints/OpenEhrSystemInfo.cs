// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json.Serialization;
using Ignixa.OpenEhr.Api.ContentNegotiation;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>The system information document returned by <c>OPTIONS /</c> (ITS-REST "Capability / system information").</summary>
public sealed record OpenEhrSystemInfo
{
    private static readonly ImmutableArray<string> ResourceRoutes =
    [
        "/definition/template/adl1.4",
        "/definition/template/adl1.4/{template_id}",
        "/definition/template/adl1.4/{template_id}/example",
        "/definition/query/{pattern?}",
        "/definition/query/{name}/{version?}",
        "/definition/query/{name}/{version}",
        "/ehr/{ehr_id}/directory",
        "/ehr/{ehr_id}/directory/{version_uid}",
        "/ehr/{ehr_id}/tags",
        "/ehr/{ehr_id}/composition/{uid_based_id}/tags",
        "/ehr/{ehr_id}/composition/{uid_based_id}/tags/{key}",
        "/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags",
        "/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags/{key}",
        "/tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}",
        "/tenant/{tenantId}/admin/ehr/{ehr_id}",
        "/tenant/{tenantId}/admin/ehr/{ehr_id}/composition/{uid}",
        "/tenant/{tenantId}/admin/fhir-connect/$reload",
        "/tenant/{tenantId}/admin/fhir-sync/failed-receipts",
    ];

    private static readonly OpenEhrSystemInfo WithoutQuery = new(["/definition", "/ehr", "/admin", .. ResourceRoutes]);
    private static readonly OpenEhrSystemInfo WithQuery =
        new(["/definition", "/ehr", "/query", "/admin", .. ResourceRoutes, "/query/aql", "/query/{name}/{version?}"]);

    private OpenEhrSystemInfo(ImmutableArray<string> endpoints)
    {
        Endpoints = endpoints;
    }

    /// <summary>
    /// Gets the system information for this build, listing <c>/query</c> only when the AQL endpoints are mapped
    /// (<see cref="Configuration.OpenEhrAqlOptions.Enabled"/>).
    /// </summary>
    public static OpenEhrSystemInfo For(bool aqlEnabled) => aqlEnabled ? WithQuery : WithoutQuery;

    /// <summary>Gets the solution name.</summary>
    [JsonPropertyName("solution")]
    public string Solution => "Ignixa openEHR";

    /// <summary>Gets the solution version: the Api assembly's informational version without build metadata.</summary>
    [JsonPropertyName("solution_version")]
    public string SolutionVersion { get; } = ReadSolutionVersion();

    /// <summary>Gets the vendor.</summary>
    [JsonPropertyName("vendor")]
    public string Vendor => "Ignixa";

    /// <summary>Gets the openEHR REST API specification release implemented.</summary>
    [JsonPropertyName("restapi_specs_version")]
    public string RestApiSpecsVersion => "1.1.0";

    /// <summary>Gets the conformance profile claimed.</summary>
    [JsonPropertyName("conformance_profile")]
    public string ConformanceProfile => "CORE";

    /// <summary>Gets the API groups and selected mapped route templates.</summary>
    [JsonPropertyName("endpoints")]
    public IReadOnlyList<string> Endpoints { get; }

    /// <summary>Gets the resource media types available on applicable routes, an Ignixa extension to the system statement.</summary>
    [JsonPropertyName("media_types")]
    public IReadOnlyList<string> MediaTypes { get; } = ImmutableArray.Create(
        OpenEhrMediaTypes.Json,
        OpenEhrMediaTypes.Xml,
        OpenEhrMediaTypes.WebTemplate,
        OpenEhrMediaTypes.FlatWebTemplate,
        OpenEhrMediaTypes.StructuredWebTemplate);

    private static string ReadSolutionVersion()
    {
        string version = typeof(OpenEhrSystemInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("The Api assembly has no informational version.");
        int metadata = version.IndexOf('+', StringComparison.Ordinal);

        return metadata < 0 ? version : version[..metadata];
    }
}
