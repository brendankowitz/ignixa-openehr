// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>Storage settings, bound from <c>OpenEhr:Storage</c> and validated at host start.</summary>
internal sealed class OpenEhrStorageOptions
{
    /// <summary>The configuration section these options bind from.</summary>
    public const string SectionName = "OpenEhr:Storage";

    /// <summary>The in-memory provider: not durable, for development and tests.</summary>
    public const string InMemoryProvider = "InMemory";

    /// <summary>
    /// Gets or sets the storage provider. <see cref="InMemoryProvider"/> (the default, compared case-insensitively) is the
    /// only one this build has; the SQL Server provider is added with its data layer.
    /// </summary>
    public string Provider { get; set; } = InMemoryProvider;

    /// <summary>Gets a value indicating whether <see cref="Provider"/> selects the in-memory store.</summary>
    public bool IsInMemory => string.Equals(Provider, InMemoryProvider, StringComparison.OrdinalIgnoreCase);
}
