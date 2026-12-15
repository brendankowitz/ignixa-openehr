// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Fails host start when the bound <see cref="FhirIntegrationOptions"/> break the Application's rules
/// (<see cref="FhirIntegrationOptionsValidator"/>), with each failure under the section name
/// (<c>OpenEhr:FhirIntegration:Tenants[0].SourceBaseUrl: ...</c>), or configure a tenant this host does not serve
/// (<see cref="ITenantRegistry.IsKnown"/>; in single-tenant mode only its one tenant is served): that tenant's FHIR
/// Connect routes would never resolve, and its bootstrap would provision templates no route reaches. The Application
/// validates its rules again when it snapshots the options (<see cref="FhirIntegrationSettings"/>); validating here makes
/// every failure the host's usual <see cref="OptionsValidationException"/>, raised as soon as the options are first read,
/// before the bootstrap sends anything. The messages never quote a configured value.
/// </summary>
internal sealed class FhirIntegrationOptionsValidation(ITenantRegistry tenants) : IValidateOptions<FhirIntegrationOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, FhirIntegrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [.. FhirIntegrationOptionsValidator.Validate(options).Select(failure => $"{FhirIntegrationOptionsSetup.SectionName}:{failure}")];

        // A tenant number that is not positive is the Application's failure above; tenant 0 is never served either.
        for (int index = 0; index < options.Tenants.Count; index++)
        {
            if (options.Tenants[index] is { TenantId: > 0 } tenant && !tenants.IsKnown(tenant.TenantId))
            {
                failures.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{FhirIntegrationOptionsSetup.SectionName}:Tenants[{index}].TenantId: the tenant is not served by this host."));
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
