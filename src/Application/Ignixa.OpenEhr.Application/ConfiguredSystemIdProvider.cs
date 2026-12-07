// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Reads system ids from <see cref="OpenEhrApplicationOptions"/>. Every configured id is validated on construction (only
/// printable ASCII, no <c>"</c>, and a valid OBJECT_VERSION_ID <c>creating_system_id</c>) and copied, so later changes
/// to the options have no effect.
/// </summary>
public sealed class ConfiguredSystemIdProvider : ISystemIdProvider
{
    private readonly string _defaultSystemId;
    private readonly Dictionary<int, string> _tenantSystemIds = [];

    /// <summary>Initializes a new instance of the <see cref="ConfiguredSystemIdProvider"/> class.</summary>
    /// <exception cref="ArgumentException">
    /// A system id is not set, holds a character other than printable ASCII or a <c>"</c>, or is not a valid creating
    /// system id; or a tenant number is not positive.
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
    // ETag, a URI and a log line: printable ASCII without '"'. That is checked first, so a rejected id is never echoed;
    // ObjectVersionId.Create then owns the creating_system_id rule, and its FormatException carries the reason.
    private static string Validated(string? systemId, string name, string paramName)
    {
        if (systemId is null)
        {
            throw new ArgumentException($"{name}: the system id is not set.", paramName);
        }

        if (systemId.Any(c => c is < ' ' or > '~' or '"'))
        {
            throw new ArgumentException(
                $"{name}: a system id may hold only printable ASCII characters, and no '\"'; it has a control, non-ASCII or quote character.",
                paramName);
        }

        try
        {
            _ = ObjectVersionId.Create(Guid.Empty.ToString("D"), systemId, 1);
            return systemId;
        }
        catch (FormatException exception)
        {
            throw new ArgumentException($"{name}: '{systemId}' is not a valid system id. {exception.Message}", paramName, exception);
        }
    }
}