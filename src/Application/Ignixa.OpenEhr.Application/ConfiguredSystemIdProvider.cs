// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Reads system ids from <see cref="OpenEhrApplicationOptions"/>. Every configured id is validated on construction (it
/// must be a <see cref="HierObjectId"/> root without an extension, that is a UID: a UUID, an ISO OID or an INTERNET_ID)
/// and copied, so later changes to the options have no effect.
/// </summary>
public sealed class ConfiguredSystemIdProvider : ISystemIdProvider
{
    private readonly string _defaultSystemId;
    private readonly Dictionary<int, string> _tenantSystemIds = [];

    /// <summary>Initializes a new instance of the <see cref="ConfiguredSystemIdProvider"/> class.</summary>
    /// <exception cref="ArgumentException">
    /// A system id is not set or is not a UID without an extension (see <see cref="HierObjectId.TryParse"/>); or a tenant
    /// number is not positive. The message names the option and never echoes the rejected value.
    /// </exception>
    public ConfiguredSystemIdProvider(OpenEhrApplicationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _defaultSystemId = Validated(options.DefaultSystemId, nameof(OpenEhrApplicationOptions.DefaultSystemId), nameof(options));
        foreach ((int tenant, string systemId) in options.TenantSystemIds)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{nameof(OpenEhrApplicationOptions.TenantSystemIds)}[{tenant}]");
            if (tenant <= 0)
            {
                throw new ArgumentException(
                    $"{name}: tenant numbers are positive; tenant 0 is reserved and never addressable.", nameof(options));
            }

            _tenantSystemIds[tenant] = Validated(systemId, name, nameof(options));
        }
    }

    /// <inheritdoc />
    public string GetSystemId(TenantId tenantId)
    {
        TenantId.ThrowIfDefault(tenantId);
        return _tenantSystemIds.GetValueOrDefault(tenantId.Value, _defaultSystemId);
    }

    // A system id is stamped into every version uid (as its creating_system_id), audit and ETag, so it must be what Rm
    // accepts there and safe verbatim in a header, a quoted ETag, a URI and a log line. The rule is Rm's own: a
    // HIER_OBJECT_ID root with no '::' extension, which is a UID (ASCII letters and digits, with '-', '_' and '.' inside),
    // the same UID rule ObjectVersionId applies to creating_system_id. That rules out quotes, whitespace, control and
    // non-ASCII characters, so no further check is needed. The message never echoes a rejected value.
    private static string Validated(string? systemId, string name, string paramName)
    {
        if (systemId is null)
        {
            throw new ArgumentException($"{name}: the system id is not set.", paramName);
        }

        if (!HierObjectId.TryParse(systemId, out HierObjectId? id) || id.Extension is not null)
        {
            throw new ArgumentException(
                $"{name}: a system id must be a UID (a UUID, an ISO OID or an INTERNET_ID: dot-separated labels of ASCII "
                + "letters and digits, with hyphens or underscores inside a label) with no '::' extension.",
                paramName);
        }

        return systemId;
    }
}
