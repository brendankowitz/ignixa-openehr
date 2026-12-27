// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>The outcome of <see cref="SchemaProbe.ProbeAsync"/>.</summary>
/// <param name="Status">What the probe found.</param>
/// <param name="RequiredVersion">The version this code requires, <see cref="SchemaDeployer.LatestVersion"/>.</param>
/// <param name="LedgerVersion">The highest version the ledger records, when the probe read one.</param>
public sealed record SchemaProbeResult(SchemaProbeStatus Status, int RequiredVersion, int? LedgerVersion)
{
    /// <summary>Gets a value indicating whether the ledger is compatible and records a version newer than required.</summary>
    public bool IsNewer => Status == SchemaProbeStatus.Compatible && LedgerVersion > RequiredVersion;
}
