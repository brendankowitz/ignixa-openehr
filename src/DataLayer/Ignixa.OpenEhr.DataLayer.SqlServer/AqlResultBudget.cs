// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The bytes of returned values still available to one execution under <see cref="SqlServerAqlOptions.MaxResultBytes"/>.
/// Not thread-safe: one materializer owns it.
/// </summary>
internal sealed class AqlResultBudget(long cap)
{
    private long _used;

    /// <summary>Gets the bytes not yet charged.</summary>
    public long Remaining => cap - _used;

    /// <summary>Takes <paramref name="bytes"/> from what remains.</summary>
    /// <exception cref="AqlNotSupportedException">Fewer bytes remain; nothing is charged.</exception>
    public void Charge(long bytes)
    {
        if (bytes > Remaining)
        {
            throw Exceeded();
        }

        _used += bytes;
    }

    /// <summary>Creates the refusal for a result above the cap.</summary>
    public AqlNotSupportedException Exceeded() => new(
        AqlUnsupportedReason.Unspecified,
        $"The result is larger than {cap} bytes, the configured limit. Select fewer or smaller values, or page with LIMIT.")
    {
        IsResultLimit = true,
    };
}
