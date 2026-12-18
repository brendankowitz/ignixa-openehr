// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// The bound of a synchronous physical delete (<see cref="PurgeEhrCommand"/>, <see cref="PurgeCompositionCommand"/>):
/// the store counts the rows a purge would remove and refuses it, with nothing changed, above
/// <see cref="MaxRowsPerPurge"/>. The module registers one instance unless the host registered its own; the host does not
/// bind it from configuration yet, so until then the default holds. The value is read when each request is handled.
/// </summary>
public sealed class PhysicalDeleteOptions
{
    /// <summary>
    /// Gets or sets the most rows one purge may remove (<c>PurgeCounts.Rows</c>: the logical rows of its closure, versions,
    /// versioned objects, contributions removed and trimmed, item tags, receipts, associations, and for an EHR its record,
    /// directory link and subject link; derived rows such as a node index are not counted). Default 10000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int MaxRowsPerPurge
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 10000;
}
