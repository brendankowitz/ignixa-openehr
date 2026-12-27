// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// A monotonic work clock whose timestamps are scripted: its n-th read (from 1) returns <c>timestamp(n)</c>, in ticks. The
/// script may have side effects (cancel a token at a given read). No sleep and no real time is involved.
/// </summary>
internal sealed class ScriptedClock(Func<int, long> timestamp) : TimeProvider
{
    /// <summary>The default elapsed-time limit in ticks (30 seconds).</summary>
    public static readonly long Limit = SdtFormatOptions.DefaultMaxElapsedTime.Ticks;

    /// <summary>Gets the number of timestamps read so far.</summary>
    public int Reads { get; private set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>A clock whose first read (the start) is 0 and every later read is <paramref name="elapsed"/> ticks.</summary>
    public static ScriptedClock After(long elapsed) => new(read => read == 1 ? 0 : elapsed);

    /// <summary>A clock that never advances.</summary>
    public static ScriptedClock Frozen() => new(_ => 0);

    public override long GetTimestamp() => timestamp(++Reads);
}
