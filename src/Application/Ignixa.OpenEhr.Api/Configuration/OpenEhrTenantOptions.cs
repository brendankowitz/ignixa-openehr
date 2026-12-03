// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>A tenant configured for this host.</summary>
public sealed class OpenEhrTenantOptions
{
    /// <summary>Gets or sets the tenant id. Must be greater than 0; tenant 0 is reserved.</summary>
    public int TenantId { get; set; }
}
