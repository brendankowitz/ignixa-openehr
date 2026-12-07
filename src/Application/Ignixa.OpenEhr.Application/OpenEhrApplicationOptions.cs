// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Configuration of the openEHR application layer. <see cref="ConfiguredSystemIdProvider"/> validates and snapshots
/// the system ids when it is constructed.
/// </summary>
public sealed class OpenEhrApplicationOptions
{
    /// <summary>
    /// Gets or sets the system id of tenants without an entry in <see cref="TenantSystemIds"/>. It must be a BASE UID:
    /// a UUID (8-4-4-4-12 hexadecimal), an ISO OID (two or more dot-separated integers without leading zeros) or an
    /// INTERNET_ID (dot-separated, non-empty labels of ASCII letters, digits and hyphens, each starting and ending with
    /// a letter or digit); anything else is rejected when <see cref="ConfiguredSystemIdProvider"/> is constructed.
    /// </summary>
    public string DefaultSystemId { get; set; } = "ignixa-openehr";

    /// <summary>
    /// Gets the system id of each tenant (by tenant number) that does not use <see cref="DefaultSystemId"/>. Each id
    /// follows the same BASE UID rule as <see cref="DefaultSystemId"/>.
    /// </summary>
    public IDictionary<int, string> TenantSystemIds { get; } = new Dictionary<int, string>();

    /// <summary>Gets or sets the name of the committer recorded when a commit supplies none.</summary>
    public string DefaultCommitterName { get; set; } = "Ignixa openEHR";
}