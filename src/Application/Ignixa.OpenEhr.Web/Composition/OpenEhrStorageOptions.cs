// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Storage settings, bound from <c>OpenEhr:Storage</c> by <see cref="OpenEhrStorageOptionsSetup"/> and validated at host
/// start.
/// </summary>
internal sealed class OpenEhrStorageOptions
{
    /// <summary>The configuration section these options bind from.</summary>
    public const string SectionName = "OpenEhr:Storage";

    /// <summary>
    /// Gets or sets the SQL Server settings: set exactly when <c>OpenEhr:Storage:Provider</c> is <c>SqlServer</c>, and
    /// <see langword="null"/> for the in-memory store.
    /// </summary>
    public OpenEhrSqlServerStorageOptions? SqlServer { get; set; }

    /// <summary>Gets a value indicating whether the in-memory store (not durable; development and tests) is selected.</summary>
    public bool IsInMemory => SqlServer is null;
}
