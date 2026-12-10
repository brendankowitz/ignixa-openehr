// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Limits <see cref="SqlServerAqlExecutor"/> enforces on every query. A result that would exceed a limit is reported
/// as not supported rather than truncated. Each setter validates its value, so every instance is usable.
/// </summary>
public sealed class SqlServerAqlOptions
{
    private readonly int _maxRows = 1000;
    private readonly int _maxResultBytes = 8 * 1024 * 1024;
    private readonly TimeSpan _commandTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets the most rows one execution returns; defaults to 1000. A larger explicit fetch, or a larger result when no
    /// fetch is given, is not supported. Must be positive and below <see cref="int.MaxValue"/>.
    /// </summary>
    public int MaxRows
    {
        get => _maxRows;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfEqual(value, int.MaxValue);
            _maxRows = value;
        }
    }

    /// <summary>
    /// Gets the most bytes of returned values one execution reads; defaults to 8 MiB. Strings count as UTF-16 (two
    /// bytes per char), numbers as 16 bytes, and an object or array as 16 bytes per char of its JSON text, which bounds
    /// the parsed form. Text is read in bounded chunks and abandoned at the cap, so a stored value far above the cap
    /// costs at most the cap in memory. Must be positive.
    /// </summary>
    public int MaxResultBytes
    {
        get => _maxResultBytes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxResultBytes = value;
        }
    }

    /// <summary>
    /// Gets the SQL command timeout, rounded up to whole seconds; defaults to 30 seconds. Must be positive and at most
    /// <see cref="int.MaxValue"/> seconds, so it is never infinite.
    /// </summary>
    public TimeSpan CommandTimeout
    {
        get => _commandTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, TimeSpan.FromSeconds(int.MaxValue));
            _commandTimeout = value;
        }
    }

    internal int CommandTimeoutSeconds => (int)Math.Ceiling(_commandTimeout.TotalSeconds);
}
