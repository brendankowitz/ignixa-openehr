// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Fails host start when the bound <see cref="FhirSyncOptions"/> break the Application's rules
/// (<see cref="FhirSyncOptionsValidator"/>, against the FHIR integration's tenants), with each failure under the section
/// name (<c>OpenEhr:FhirSync:Tenants[0].Interval: ...</c>), or name a tenant this host does not serve
/// (<see cref="ITenantRegistry.IsKnown"/>), or give an <c>Interval</c> shorter than <see cref="MinimumInterval"/>. The FHIR integration refuses a tenant the host does not serve
/// (<see cref="FhirIntegrationOptionsValidation"/>), so such a sync tenant also breaks the Application's rule that it be
/// an integration tenant; for it only the host's message is reported, since it names the cause. The Application validates
/// its rules again when it snapshots the options (<see cref="FhirSyncSettings"/>); validating here makes every failure the
/// host's usual <see cref="OptionsValidationException"/>. The messages never quote a configured value.
/// </summary>
internal sealed class FhirSyncOptionsValidation(ITenantRegistry tenants, FhirIntegrationSettings integration) : IValidateOptions<FhirSyncOptions>
{
    /// <summary>The shortest <see cref="FhirSyncTenantOptions.Interval"/> this host accepts.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1);

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, FhirSyncOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // A tenant number that is not positive is the Application's failure; tenant 0 is never served either.
        List<string> unserved = [];
        for (int index = 0; index < options.Tenants.Count; index++)
        {
            if (options.Tenants[index] is { TenantId: > 0 } tenant && !tenants.IsKnown(tenant.TenantId))
            {
                unserved.Add(string.Create(CultureInfo.InvariantCulture, $"Tenants[{index}].TenantId:"));
            }
        }

        List<string> failures = [];
        foreach (string failure in FhirSyncOptionsValidator.Validate(options, integration))
        {
            if (!unserved.Any(prefix => failure.StartsWith(prefix, StringComparison.Ordinal)))
            {
                failures.Add($"{FhirSyncOptionsSetup.SectionName}:{failure}");
            }
        }

        failures.AddRange(unserved.Select(prefix => $"{FhirSyncOptionsSetup.SectionName}:{prefix} the tenant is not served by this host."));

        // The host's floor on top of the Application's "positive": a shorter delay can complete synchronously, and a run the
        // job skips at once (a refused EventSource check) would then spin the tenant's loop. Not positive is the
        // Application's failure above, so it is not repeated.
        for (int index = 0; index < options.Tenants.Count; index++)
        {
            if (options.Tenants[index] is { } tenant && tenant.Interval > TimeSpan.Zero && tenant.Interval < MinimumInterval)
            {
                failures.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{FhirSyncOptionsSetup.SectionName}:Tenants[{index}].Interval: the interval must be at least 00:00:01."));
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
