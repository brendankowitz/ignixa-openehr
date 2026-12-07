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
    /// Gets or sets the system id of tenants without an entry in <see cref="TenantSystemIds"/>. It becomes the
    /// <c>creating_system_id</c> of every version uid the server mints, so it must be what Rm accepts there: a
    /// <see cref="Rm.HierObjectId"/> root with no <c>::</c> extension, that is a UID (a UUID, an ISO OID or an
    /// INTERNET_ID: dot-separated, non-empty labels of ASCII letters and digits, with hyphens or underscores inside a
    /// label, such as <c>EMR_APP</c>). Anything else is rejected when <see cref="ConfiguredSystemIdProvider"/> is
    /// constructed.
    /// </summary>
    public string DefaultSystemId { get; set; } = "ignixa-openehr";

    /// <summary>
    /// Gets the system id of each tenant (by tenant number) that does not use <see cref="DefaultSystemId"/>. Each id
    /// follows the same UID rule as <see cref="DefaultSystemId"/>.
    /// </summary>
    public IDictionary<int, string> TenantSystemIds { get; } = new Dictionary<int, string>();

    /// <summary>Gets or sets the name of the committer recorded when a commit supplies none.</summary>
    public string DefaultCommitterName { get; set; } = "Ignixa openEHR";
}