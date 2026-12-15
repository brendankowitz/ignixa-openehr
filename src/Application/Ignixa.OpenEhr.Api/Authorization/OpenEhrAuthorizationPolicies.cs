// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Authorization;

/// <summary>The authorization policy names the Api registers.</summary>
public static class OpenEhrAuthorizationPolicies
{
    /// <summary>
    /// An authenticated caller who may access the request's tenant (<see cref="OpenEhrTenantAccessRequirement"/>). Every
    /// tenant-scoped route group applies it, so endpoints added to a group inherit it.
    /// </summary>
    public const string TenantAccess = "OpenEhrTenantAccess";

    /// <summary>
    /// An authenticated caller who may access the request's tenant (<see cref="OpenEhrTenantAccessRequirement"/>) and holds
    /// the admin role (<see cref="OpenEhrAdminRequirement"/>). The admin endpoints apply it on top of their group's
    /// <see cref="TenantAccess"/>.
    /// </summary>
    public const string Admin = "OpenEhrAdmin";
}
