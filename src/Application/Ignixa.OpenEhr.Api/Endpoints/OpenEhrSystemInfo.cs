// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>The system information document returned by <c>OPTIONS /</c> (ITS-REST "Capability / system information").</summary>
public sealed record OpenEhrSystemInfo
{
    // The route groups MapOpenEhrApi maps, and nothing else: a path must not be advertised unless it is mapped.
    private static readonly OpenEhrSystemInfo WithoutQuery = new(["/definition", "/ehr"]);
    private static readonly OpenEhrSystemInfo WithQuery = new(["/definition", "/ehr", "/query"]);

    private readonly string[] _endpoints;

    private OpenEhrSystemInfo(string[] endpoints)
    {
        _endpoints = endpoints;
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

    /// <summary>Gets the endpoint groups implemented.</summary>
    [JsonPropertyName("endpoints")]
    public IReadOnlyList<string> Endpoints => _endpoints;

    private static string ReadSolutionVersion()
    {
        string version = typeof(OpenEhrSystemInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("The Api assembly has no informational version.");
        int metadata = version.IndexOf('+', StringComparison.Ordinal);

        return metadata < 0 ? version : version[..metadata];
    }
}
