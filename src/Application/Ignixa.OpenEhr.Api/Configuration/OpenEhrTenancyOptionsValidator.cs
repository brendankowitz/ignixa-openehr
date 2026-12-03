// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Fails host start when the tenancy configuration is unusable or addresses the reserved tenant 0.</summary>
public sealed class OpenEhrTenancyOptionsValidator : IValidateOptions<OpenEhrTenancyOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, OpenEhrTenancyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];

        if (!Enum.IsDefined(options.Mode))
        {
            failures.Add($"{OpenEhrTenancyOptions.SectionName}:Mode is not a valid tenancy mode.");
        }

        if (options.Tenants.Count == 0)
        {
            failures.Add($"At least one tenant is required in {OpenEhrTenancyOptions.SectionName}:Tenants.");
        }

        if (options.Mode == TenancyMode.SingleTenant && options.Tenants.Count > 1)
        {
            failures.Add($"SingleTenant mode requires exactly one tenant, but {options.Tenants.Count} are configured.");
        }

        AddTenantIdFailures(options.Tenants, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void AddTenantIdFailures(List<OpenEhrTenantOptions> tenants, List<string> failures)
    {
        HashSet<int> seen = [];
        foreach (int tenantId in tenants.Select(tenant => tenant.TenantId))
        {
            if (tenantId == 0)
            {
                failures.Add("Tenant 0 is reserved and cannot be configured; tenant ids must be greater than 0.");
            }
            else if (tenantId < 0)
            {
                failures.Add($"Tenant id {tenantId} is invalid; tenant ids must be greater than 0.");
            }
            else if (!seen.Add(tenantId))
            {
                failures.Add($"Tenant id {tenantId} is configured more than once.");
            }
        }
    }
}
