// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Reads system ids from <see cref="OpenEhrApplicationOptions"/>. Every configured id is validated on construction (it
/// must be a BASE UID: a UUID, an ISO OID or an INTERNET_ID) and copied, so later changes to the options have no effect.
/// </summary>
public sealed partial class ConfiguredSystemIdProvider : ISystemIdProvider
{
    private readonly string _defaultSystemId;
    private readonly Dictionary<int, string> _tenantSystemIds = [];

    /// <summary>Initializes a new instance of the <see cref="ConfiguredSystemIdProvider"/> class.</summary>
    /// <exception cref="ArgumentException">
    /// A system id is not set or is not a BASE UID (a UUID, an ISO OID or an INTERNET_ID); or a tenant number is not
    /// positive. The message names the option and never echoes the rejected value.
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

    // A system id is stamped into every version uid, audit and ETag, so it must be safe verbatim in a header, a quoted
    // ETag, a URI and a log line. The BASE UID grammar guarantees that (ASCII letters, digits, '-' and '.' only), and
    // the message never echoes a rejected value. This mirrors the openEHR BASE UID rule rather than depending on Rm.
    private static string Validated(string? systemId, string name, string paramName)
    {
        if (systemId is null)
        {
            throw new ArgumentException($"{name}: the system id is not set.", paramName);
        }

        if (!BaseUid().IsMatch(systemId))
        {
            throw new ArgumentException(
                $"{name}: a system id must be a UUID (8-4-4-4-12 hexadecimal), an ISO OID (two or more dot-separated integers "
                + "without leading zeros) or an INTERNET_ID (dot-separated, non-empty labels of ASCII letters, digits and hyphens, "
                + "each starting and ending with a letter or digit).",
                paramName);
        }

        return systemId;
    }

    // UUID | ISO OID | INTERNET_ID. Anchored with \z (not $, which accepts a trailing newline); classes are explicit ASCII
    // (no \d, which matches other Unicode digits). Every UUID and OID is also an INTERNET_ID, so the alternatives only
    // name the accepted forms.
    [GeneratedRegex(
        @"\A(?:[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}"
        + @"|(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*))+"
        + @"|[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)*)\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex BaseUid();
}