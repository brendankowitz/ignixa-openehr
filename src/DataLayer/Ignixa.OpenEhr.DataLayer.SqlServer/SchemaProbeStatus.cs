// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>What <see cref="SchemaProbe.ProbeAsync"/> found, without any server-supplied text.</summary>
public enum SchemaProbeStatus
{
    /// <summary>The ledger records the version this code requires, or a newer one that still includes it.</summary>
    Compatible,

    /// <summary>The database could not be reached, or the probe's time bound elapsed; nothing is known about its schema.</summary>
    Unavailable,

    /// <summary>The database answered and <c>dbo.SchemaVersion</c> does not exist.</summary>
    LedgerMissing,

    /// <summary>The ledger exists and has no rows.</summary>
    LedgerEmpty,

    /// <summary>The ledger has rows but its highest version is below the one this code requires.</summary>
    LedgerTooOld,

    /// <summary>
    /// The ledger records a version above the one this code requires but not the required version itself, so it is neither
    /// older nor compatible; it needs reconciling out of band.
    /// </summary>
    LedgerLacksRequiredVersion,

    /// <summary>The ledger could not be read: the login lacks <c>SELECT</c> on it, or its shape is not the deployer's.</summary>
    Unreadable,
}
