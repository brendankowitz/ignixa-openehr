// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Authorization;

namespace Ignixa.OpenEhr.Api.Authorization;

/// <summary>
/// Requires that the caller holds the admin role (<see cref="Configuration.OpenEhrAuthenticationOptions.AdminRole"/>). It
/// is evaluated by <see cref="OpenEhrAdminHandler"/>.
/// </summary>
public sealed class OpenEhrAdminRequirement : IAuthorizationRequirement;
