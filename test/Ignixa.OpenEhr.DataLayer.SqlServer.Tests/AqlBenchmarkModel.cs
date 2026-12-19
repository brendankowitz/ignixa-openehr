// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The shape of the benchmark dataset and what every query over it must return. Composition <c>n</c>
/// (0 to <see cref="Compositions"/> - 1) belongs to EHR <c>n / 10</c>, at position <c>n % 10</c> within it, and holds one
/// blood pressure observation with two events. The formulas below are fixed up front, not tuned to a target, and
/// <c>AqlBenchmarkSql</c> repeats them in T-SQL; the loaded rows are checked against these results before any
/// timing is trusted.
/// </summary>
internal static class AqlBenchmarkModel
{
    public const int TenantId = 1;
    public const int Ehrs = 100_000;
    public const int CompositionsPerEhr = 10;
    public const int Compositions = Ehrs * CompositionsPerEhr;

    /// <summary>The clinical hypertension cut-off; about 45% of events are at or above it.</summary>
    public const int SystolicThreshold = 140;

    // 5, 11, 3 and 7 are coprime to the moduli 91 and 41, so every residue occurs.
    public static int Systolic1(long n) => 90 + (int)(n * 5 % 91);

    public static int Systolic2(long n) => 90 + (int)((n * 11 + 17) % 91);

    public static int Diastolic1(long n) => 60 + (int)(n * 3 % 41);

    public static int Diastolic2(long n) => 60 + (int)((n * 7 + 5) % 41);

    /// <summary>The time of event <paramref name="eventIndex"/> (0 or 1) of the composition at <paramref name="position"/> of EHR <paramref name="ehrNumber"/>.</summary>
    public static string EventTime(long ehrNumber, int position, int eventIndex) =>
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            .AddSeconds((position * 86_400L) + (ehrNumber % 1440 * 60) + (eventIndex * 300L))
            .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// The EHR number encoded in the last six bytes of an EHR id (see <c>AqlBenchmarkSql</c>). Those bytes are not
    /// reordered by .NET's mixed-endian <see cref="Guid"/> layout.
    /// </summary>
    public static long EhrNumber(Guid ehrId)
    {
        byte[] bytes = ehrId.ToByteArray();
        long number = 0;
        for (int i = 10; i < 16; i++)
        {
            number = (number << 8) | bytes[i];
        }

        return number;
    }

    /// <summary>The systolic events at or above the threshold, and the compositions with at least one.</summary>
    public static (long Events, long Compositions) ExpectedHypertensive(long total = Compositions)
    {
        long events = 0;
        long compositions = 0;
        for (long n = 0; n < total; n++)
        {
            int hits = (Systolic1(n) >= SystolicThreshold ? 1 : 0) + (Systolic2(n) >= SystolicThreshold ? 1 : 0);
            events += hits;
            compositions += hits > 0 ? 1 : 0;
        }

        return (events, compositions);
    }

    /// <summary>The (time, systolic) of every event of EHR <paramref name="ehrNumber"/>, in time order.</summary>
    public static IReadOnlyList<(string Time, decimal Systolic)> ExpectedEvents(long ehrNumber)
    {
        List<(string, decimal)> events = [];
        for (int position = 0; position < CompositionsPerEhr; position++)
        {
            long n = (ehrNumber * CompositionsPerEhr) + position;
            events.Add((EventTime(ehrNumber, position, 0), Systolic1(n)));
            events.Add((EventTime(ehrNumber, position, 1), Systolic2(n)));
        }

        return events;
    }
}
