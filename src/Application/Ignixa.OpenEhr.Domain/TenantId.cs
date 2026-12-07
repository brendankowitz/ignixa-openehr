// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Runtime.CompilerServices;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Identifies a tenant. Tenant 0 is reserved and never addressable, so a valid tenant id is a positive integer.
/// <c>default(TenantId)</c> (value 0) exists only because structs cannot forbid it; ports reject it with
/// <see cref="ThrowIfDefault"/>.
/// </summary>
public readonly record struct TenantId
{
    /// <summary>Initializes a new instance of the <see cref="TenantId"/> struct.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is zero or negative.</exception>
    public TenantId(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, 0);
        Value = value;
    }

    /// <summary>Gets the tenant number; 0 only for <c>default(TenantId)</c>.</summary>
    public int Value { get; }

    /// <summary>Gets a value indicating whether this is <c>default(TenantId)</c>, which addresses no tenant.</summary>
    public bool IsDefault => Value == 0;

    /// <summary>Throws when <paramref name="tenantId"/> is <c>default(TenantId)</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    public static void ThrowIfDefault(TenantId tenantId, [CallerArgumentExpression(nameof(tenantId))] string? paramName = null)
    {
        if (tenantId.IsDefault)
        {
            throw new ArgumentException("The tenant id is not set; tenant 0 is reserved and never addressable.", paramName);
        }
    }

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
