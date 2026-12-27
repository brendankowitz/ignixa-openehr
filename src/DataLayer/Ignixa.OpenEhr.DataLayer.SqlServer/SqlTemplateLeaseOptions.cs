// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Bounded timing for the database-wide SQL template lease.</summary>
public sealed class SqlTemplateLeaseOptions
{
    /// <summary>Creates validated lease timing in whole seconds.</summary>
    public SqlTemplateLeaseOptions(int lifetimeSeconds = 30, int renewalIntervalSeconds = 5, int safetyMarginSeconds = 5)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lifetimeSeconds, 4);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lifetimeSeconds, 300);
        ArgumentOutOfRangeException.ThrowIfLessThan(renewalIntervalSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(renewalIntervalSeconds * 3L, lifetimeSeconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(safetyMarginSeconds, renewalIntervalSeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(safetyMarginSeconds + (2L * renewalIntervalSeconds), lifetimeSeconds);
        LifetimeSeconds = lifetimeSeconds;
        RenewalIntervalSeconds = renewalIntervalSeconds;
        SafetyMarginSeconds = safetyMarginSeconds;
    }

    /// <summary>Gets the server lease lifetime, in seconds.</summary>
    public int LifetimeSeconds { get; }

    /// <summary>Gets the renewal cadence, in seconds.</summary>
    public int RenewalIntervalSeconds { get; }

    /// <summary>Gets the local safety margin, in seconds, subtracted from the lifetime.</summary>
    public int SafetyMarginSeconds { get; }
}
