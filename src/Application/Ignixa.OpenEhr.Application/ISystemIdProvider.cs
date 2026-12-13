// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application;

/// <summary>Supplies the <c>system_id</c> of a tenant: the creating system id of its new version uids and its audits.</summary>
public interface ISystemIdProvider
{
    /// <summary>Gets the system id of <paramref name="tenantId"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    string GetSystemId(TenantId tenantId);
}