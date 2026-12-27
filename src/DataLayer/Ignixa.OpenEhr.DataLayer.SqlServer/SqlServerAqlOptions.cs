// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Limits for <see cref="SqlServerAqlExecutor"/> work admission, query shape, and results. A result that would exceed
/// a result limit is reported as not supported rather than truncated. Each setter validates its value.
/// </summary>
public sealed class SqlServerAqlOptions
{
    private readonly int _maxRows = 1000;
    private readonly int _maxResultBytes = 8 * 1024 * 1024;
    private readonly TimeSpan _commandTimeout = TimeSpan.FromSeconds(30);
    private readonly int _maxContainmentNodes = 48;
    private readonly int _maxJoinUnits = 128;
    private readonly int _maxProjectedPaths = 32;
    private readonly int _maxPredicateTerms = 64;
    private readonly int _maxConcurrentQueries = 16;
    private readonly int _maxConcurrentQueriesPerTenant = 4;
    private readonly TimeSpan _admissionWaitTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets the positive limit on concurrent AQL calls across all tenants of one executor; defaults to 16.</summary>
    public int MaxConcurrentQueries
    {
        get => _maxConcurrentQueries;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxConcurrentQueries = value;
        }
    }

    /// <summary>Gets the positive limit on concurrent AQL calls for one tenant of one executor; defaults to 4.</summary>
    public int MaxConcurrentQueriesPerTenant
    {
        get => _maxConcurrentQueriesPerTenant;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxConcurrentQueriesPerTenant = value;
        }
    }

    /// <summary>Gets the finite, positive time an AQL call can wait for admission; defaults to 250 milliseconds.</summary>
    public TimeSpan AdmissionWaitTimeout
    {
        get => _admissionWaitTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _admissionWaitTimeout = value;
        }
    }

    /// <summary>Gets the positive limit on FROM nodes, including Boolean groups; defaults to 48.</summary>
    public int MaxContainmentNodes
    {
        get => _maxContainmentNodes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxContainmentNodes = value;
        }
    }

    /// <summary>Gets the positive budget for estimated containment and path joins; defaults to 128.</summary>
    public int MaxJoinUnits
    {
        get => _maxJoinUnits;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxJoinUnits = value;
        }
    }

    /// <summary>Gets the positive limit on SELECT columns plus ORDER BY paths; defaults to 32.</summary>
    public int MaxProjectedPaths
    {
        get => _maxProjectedPaths;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxProjectedPaths = value;
        }
    }

    /// <summary>Gets the positive limit on predicate terms, including Boolean nodes and MATCHES values; defaults to 64.</summary>
    public int MaxPredicateTerms
    {
        get => _maxPredicateTerms;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxPredicateTerms = value;
        }
    }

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
    /// bytes per char), nulls as four bytes, numbers as 16 bytes, a whole object (<c>SELECT c</c>) as its UTF-8 text plus 64 bytes, and
    /// any other object or array as 16 bytes per char of its JSON text, which bounds the parsed form. Text is read in
    /// bounded chunks and abandoned at the cap, so a value far above the cap is never held whole. Must be positive.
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
