// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Tenancy settings, bound from <c>OpenEhr:Tenancy</c>.</summary>
public sealed class OpenEhrTenancyOptions
{
    /// <summary>The configuration section these options bind from.</summary>
    public const string SectionName = "OpenEhr:Tenancy";

    /// <summary>Gets or sets the tenancy mode.</summary>
    public TenancyMode Mode { get; set; } = TenancyMode.SingleTenant;

    /// <summary>Gets the configured tenants.</summary>
    [SuppressMessage(
        "Design",
        "CA1002:Do not expose generic lists",
        Justification = "Options type bound from configuration; the binder populates the list in place.")]
    public List<OpenEhrTenantOptions> Tenants { get; } = [];
}
