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
    // The route groups MapOpenEhrApi maps, and nothing else: a path must not be advertised before it is implemented.
    // Later sub-tasks add "/ehr" and "/query" here as they map those groups.
    private static readonly string[] ImplementedEndpoints = ["/definition"];

    private OpenEhrSystemInfo()
    {
    }

    /// <summary>Gets the system information for this build.</summary>
    public static OpenEhrSystemInfo Current { get; } = new();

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
    public IReadOnlyList<string> Endpoints => ImplementedEndpoints;

    private static string ReadSolutionVersion()
    {
        string version = typeof(OpenEhrSystemInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("The Api assembly has no informational version.");
        int metadata = version.IndexOf('+', StringComparison.Ordinal);

        return metadata < 0 ? version : version[..metadata];
    }
}
