// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Authorization;

/// <summary>
/// Decides whether the caller holds the admin role: one of its <see cref="OpenEhrAuthenticationOptions.AdminRoleClaim"/>
/// claims, each a space-separated list as the tenant claim is, holds exactly (ordinal)
/// <see cref="OpenEhrAuthenticationOptions.AdminRole"/>. In <see cref="OpenEhrAuthenticationMode.LocalDemo"/>, the
/// anonymous local demo, it succeeds without a role, but only in the Development environment: startup validation already
/// refuses LocalDemo elsewhere and the LocalDemo scheme authenticates no one elsewhere, and this handler does not rely on
/// either. Otherwise it does not succeed and the authenticated caller receives 403.
/// </summary>
public sealed class OpenEhrAdminHandler(IOptions<OpenEhrAuthenticationOptions> settings, IHostEnvironment environment)
    : AuthorizationHandler<OpenEhrAdminRequirement>
{
    private const char ClaimValueSeparator = ' ';

    /// <inheritdoc />
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, OpenEhrAdminRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);

        OpenEhrAuthenticationOptions authentication = settings.Value;
        bool localDemo = authentication.Mode == OpenEhrAuthenticationMode.LocalDemo && environment.IsDevelopment();
        if (localDemo
            || context.User.FindAll(authentication.AdminRoleClaim)
                .SelectMany(claim => claim.Value.Split(ClaimValueSeparator, StringSplitOptions.RemoveEmptyEntries))
                .Contains(authentication.AdminRole, StringComparer.Ordinal))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
