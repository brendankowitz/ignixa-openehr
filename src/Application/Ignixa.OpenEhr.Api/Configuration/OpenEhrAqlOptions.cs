// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>
/// The AQL endpoints' settings, read from <c>OpenEhr:Api:Aql</c> setting by setting
/// (<see cref="OpenEhrAqlOptionsSetup"/>) and validated at host start (<see cref="OpenEhrAqlOptionsValidator"/>).
/// </summary>
public sealed class OpenEhrAqlOptions
{
    /// <summary>The configuration section these options are read from.</summary>
    public const string SectionName = "OpenEhr:Api:Aql";

    /// <summary>The default <see cref="MaxQueryLength"/>: 16 Ki characters, far above any hand-written or stored AQL.</summary>
    public const int DefaultMaxQueryLength = 16 * 1024;

    /// <summary>The highest <see cref="MaxQueryLength"/>: 1 Mi characters.</summary>
    public const int MaxQueryLengthLimit = 1024 * 1024;

    /// <summary>The default <see cref="MaxQueryParameters"/>: 64.</summary>
    public const int DefaultMaxQueryParameters = 64;

    /// <summary>The highest <see cref="MaxQueryParameters"/>: 1,024.</summary>
    public const int MaxQueryParametersLimit = 1024;

    /// <summary>The default <see cref="MaxQueryParameterValueLength"/>: 4 Ki characters.</summary>
    public const int DefaultMaxQueryParameterValueLength = 4 * 1024;

    /// <summary>The highest <see cref="MaxQueryParameterValueLength"/>: 1 Mi characters.</summary>
    public const int MaxQueryParameterValueLengthLimit = 1024 * 1024;

    /// <summary>
    /// Gets or sets a value indicating whether the <c>/query</c> execution endpoints are mapped and listed by
    /// <c>OPTIONS /</c>. Stored query definitions remain available when execution is disabled.
    /// False by default: one query can be expensive, and the SQL Server store shares one database across tenants, so
    /// running client queries is a deployment decision, not a default.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the most characters of the query text (<c>q</c>).</summary>
    public int MaxQueryLength { get; set; } = DefaultMaxQueryLength;

    /// <summary>Gets or sets the most query parameters one request may bind (zero refuses every parameter).</summary>
    public int MaxQueryParameters { get; set; } = DefaultMaxQueryParameters;

    /// <summary>Gets or sets the most characters of one string query parameter value.</summary>
    public int MaxQueryParameterValueLength { get; set; } = DefaultMaxQueryParameterValueLength;
}
