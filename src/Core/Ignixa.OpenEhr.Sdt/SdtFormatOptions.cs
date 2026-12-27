// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Limits, clock and terminology for one FLAT or STRUCTURED operation. Every limit is checked when it is set, so an
/// instance is always valid; a refusal for exceeding one carries the issue code named on the property and the fixed
/// message <c>Format limit exceeded.</c>. Instances are immutable and may be shared between threads.
/// </summary>
public sealed record SdtFormatOptions
{
    /// <summary>The largest <see cref="MaxSegments"/> and <see cref="MaxDepth"/>.</summary>
    public const int MaxNestingCeiling = 256;

    /// <summary>The largest <see cref="MaxSuffixes"/> in this revision of the field language.</summary>
    public const int MaxSuffixesCeiling = 2;

    private const int ByteBufferCeiling = 0x7FFFFFC7 - 1;

    // A JSON-escaped key is at most six UTF-8 bytes per UTF-16 unit; that raw bound must fit one buffer.
    private const int KeyLengthCeiling = 0x7FFFFFC7 / 6;

    /// <summary>The default <see cref="MaxElapsedTime"/>, 30 seconds.</summary>
    public static readonly TimeSpan DefaultMaxElapsedTime = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly ImmutableArray<SdtTerminologyRow> _terminologyRows = [];

    /// <summary>Gets the options used when none are given.</summary>
    internal static SdtFormatOptions Default { get; } = new();

    /// <summary>Maximum UTF-8 bytes of the JSON input value (<c>input-limit</c>). Default 64 MiB; below <see cref="Array.MaxLength"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or not below <see cref="Array.MaxLength"/>.</exception>
    public int MaxInputBytes { get; init => field = InRange(value, 1, ByteBufferCeiling); } = 64 * 1024 * 1024;

    /// <summary>
    /// Maximum physical property visits and, counted separately, logical leaf fields (<c>key-limit</c>). Default 100,000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxKeys { get; init => field = InRange(value, 1, int.MaxValue); } = 100_000;

    /// <summary>
    /// Maximum decoded UTF-16 code units of a key, local and as the equivalent full key (<c>key-length-limit</c>).
    /// Default 4096; at most <see cref="Array.MaxLength"/> / 6, so the escaped form of a key at the limit fits one buffer.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or is above the ceiling.</exception>
    public int MaxKeyLength { get; init => field = InRange(value, 1, KeyLengthCeiling); } = 4096;

    /// <summary>Maximum segments of a key, counting the root or <c>ctx</c> (<c>segment-limit</c>). Default 128; at most 256.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or is above 256.</exception>
    public int MaxSegments { get; init => field = InRange(value, 1, MaxNestingCeiling); } = 128;

    /// <summary>Maximum <c>|</c> suffixes of a key (<c>suffix-limit</c>). Default 2; at most 2.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or is above 2.</exception>
    public int MaxSuffixes { get; init => field = InRange(value, 1, MaxSuffixesCeiling); } = MaxSuffixesCeiling;

    /// <summary>Largest occurrence or suffix index, inclusive (<c>index-limit</c>). Default 99,999; zero allows only index 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not below <see cref="int.MaxValue"/>.</exception>
    public int MaxIndex { get; init => field = InRange(value, 0, int.MaxValue - 1); } = 99_999;

    /// <summary>Maximum items of one list or array (<c>array-limit</c>). Default 100,000; below <see cref="Array.MaxLength"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or not below <see cref="Array.MaxLength"/>.</exception>
    public int MaxArrayLength { get; init => field = InRange(value, 1, ByteBufferCeiling); } = 100_000;

    /// <summary>
    /// Maximum nesting, counted separately for the JSON, the expanded RM graph and template routes; the root is 1
    /// (<c>depth-limit</c>). Default 128; at most 256.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or is above 256.</exception>
    public int MaxDepth { get; init => field = InRange(value, 1, MaxNestingCeiling); } = 128;

    /// <summary>
    /// Maximum encoded bytes of one primitive value or whole typed fragment, including JSON quotes (<c>value-limit</c>).
    /// Default 8 MiB; below <see cref="Array.MaxLength"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or not below <see cref="Array.MaxLength"/>.</exception>
    public int MaxValueBytes { get; init => field = InRange(value, 1, ByteBufferCeiling); } = 8 * 1024 * 1024;

    /// <summary>
    /// Maximum staged occurrences and RM objects (<c>node-limit</c>), every object a canonical fragment decodes included,
    /// charged before it is decoded. Default 200,000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxNodes { get; init => field = InRange(value, 1, int.MaxValue); } = 200_000;

    /// <summary>Maximum UTF-16 code units of decoded, copied and generated text (<c>text-limit</c>). Default 32 Mi.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public long MaxTextCharacters
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 32L * 1024 * 1024;

    /// <summary>Maximum work units, charged before the work (<c>work-limit</c>). Default 4,000,000.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxWorkUnits { get; init => field = InRange(value, 1, int.MaxValue); } = 4_000_000;

    /// <summary>
    /// Maximum diagnostics, including the slot reserved for the final <c>diagnostic-limit</c> error. Default 1,024.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxIssues { get; init => field = InRange(value, 1, int.MaxValue); } = 1024;

    /// <summary>
    /// Maximum UTF-8 bytes of the written JSON (<c>output-limit</c>), which must also fit <see cref="MaxInputBytes"/> so
    /// the reader accepts it. Default 64 MiB; below <see cref="Array.MaxLength"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or not below <see cref="Array.MaxLength"/>.</exception>
    public int MaxOutputBytes { get; init => field = InRange(value, 1, ByteBufferCeiling); } = 64 * 1024 * 1024;

    /// <summary>Gets the clock read once per operation when a time must be derived. Default <see cref="TimeProvider.System"/>.</summary>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public TimeProvider Clock
    {
        get => _clock;
        init => _clock = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Maximum elapsed time of one operation (a read, a write or an example), measured on <see cref="WorkClock"/> from its
    /// start (<c>work-limit</c>). A safety net behind the deterministic limits, not a timer: it is polled when work is
    /// charged (the first charge and every 64th charge: calls 1, 64, 128, …), inside large batches and before success, and never interrupts
    /// running work. Default 30 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive (including <see cref="Timeout.InfiniteTimeSpan"/>).</exception>
    public TimeSpan MaxElapsedTime { get; init => field = PositiveTime(value); } = DefaultMaxElapsedTime;

    /// <summary>
    /// Gets the monotonic clock <see cref="MaxElapsedTime"/> is measured on. Default <see cref="TimeProvider.System"/>. It
    /// is not <see cref="Clock"/>, which a host may freeze.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public TimeProvider WorkClock
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = TimeProvider.System;

    /// <summary>
    /// Gets the token of the operation, observed on every charge; when it is canceled the operation throws
    /// <see cref="OperationCanceledException"/> carrying it, never a refusal. Default <see cref="CancellationToken.None"/>.
    /// </summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>
    /// Gets the terms used to resolve context short forms in both directions; no other terminology service is consulted.
    /// Default empty.
    /// </summary>
    /// <exception cref="ArgumentException">The list is uninitialized or holds a <see langword="null"/> row.</exception>
    public ImmutableArray<SdtTerminologyRow> TerminologyRows
    {
        get => _terminologyRows;
        init => _terminologyRows = value.IsDefault || value.Contains(null!)
            ? throw new ArgumentException("The terminology rows are uninitialized or hold a null row.", nameof(value))
            : value;
    }

    private static int InRange(int value, int minimum, int maximum)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, minimum);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, maximum);
        return value;
    }

    private static TimeSpan PositiveTime(TimeSpan value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
        return value;
    }
}
