// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>How tenants are addressed and enumerated by this host.</summary>
public enum TenancyMode
{
    /// <summary>Several tenants, addressed only through <c>/tenant/{tenantId}/openehr/v1</c>.</summary>
    MultiTenant,

    /// <summary>Exactly one tenant, addressed through <c>/openehr/v1</c> as well as its tenant route.</summary>
    SingleTenant,
}
