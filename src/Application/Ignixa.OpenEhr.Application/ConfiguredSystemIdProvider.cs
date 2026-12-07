// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Reads system ids from <see cref="OpenEhrApplicationOptions"/>. Every configured id is validated as an
/// OBJECT_VERSION_ID <c>creating_system_id</c> on construction and copied, so later changes to the options have no effect.
/// </summary>
public sealed class ConfiguredSystemIdProvider : ISystemIdProvider
{
    private readonly string _defaultSystemId;
    private readonly Dictionary<int, string> _tenantSystemIds = [];

    /// <summary>Initializes a new instance of the <see cref="ConfiguredSystemIdProvider"/> class.</summary>
    /// <exception cref="ArgumentException">A system id is not a valid creating system id, or a tenant number is not positive.</exception>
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

    // ObjectVersionId.Create owns the creating_system_id rule; its FormatException carries the reason.
    private static string Validated(string? systemId, string name, string paramName)
    {
        if (systemId is null)
        {
            throw new ArgumentException($"{name}: the system id is not set.", paramName);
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