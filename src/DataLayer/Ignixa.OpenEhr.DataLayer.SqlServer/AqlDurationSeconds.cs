// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Data.SqlTypes;
using System.Globalization;
using System.Numerics;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// A string read as a duration: the seconds of the openEHR <c>to_seconds</c>, exactly. The whole seconds and the fraction
/// are apart because together they can need more digits than a SQL decimal has; both carry the sign.
/// </summary>
internal readonly record struct AqlDurationSeconds(SqlDecimal Whole, SqlDecimal Fraction)
{
    /// <summary>BASE 1.2.0 Time_Definitions Average_days_in_year, 365.24 days.</summary>
    public const long SecondsPerYear = 31_556_736;

    /// <summary>BASE 1.2.0 Time_Definitions Average_days_in_month, 30.42 days.</summary>
    public const long SecondsPerMonth = 2_628_288;

    public const long SecondsPerDay = 86_400;

    /// <summary>The most fractional digits a duration can have, which is the scale of <see cref="Fraction"/>.</summary>
    public const int FractionDigits = 28;

    /// <summary>Reads any openEHR spelling; null for text that is no duration.</summary>
    public static AqlDurationSeconds? Read(string text)
    {
        if (!Iso8601Duration.TryParse(text, out Iso8601Duration duration))
        {
            return null;
        }

        decimal seconds = duration.Seconds ?? 0;
        decimal wholeSeconds = decimal.Truncate(seconds);
        decimal fraction = seconds - wholeSeconds;
        BigInteger whole = new BigInteger(wholeSeconds)
            + (new BigInteger(duration.Years ?? 0) * SecondsPerYear)
            + (new BigInteger(duration.Months ?? 0) * SecondsPerMonth)
            + (new BigInteger(duration.Weeks ?? 0) * 7 * SecondsPerDay)
            + (new BigInteger(duration.Days ?? 0) * SecondsPerDay)
            + (new BigInteger(duration.Hours ?? 0) * 3600)
            + (new BigInteger(duration.Minutes ?? 0) * 60);
        if (duration.IsNegative)
        {
            whole = -whole;
            fraction = -fraction;
        }

        return new(
            SqlDecimal.ConvertToPrecScale(SqlDecimal.Parse(whole.ToString(CultureInfo.InvariantCulture)), 38, 0),
            SqlDecimal.ConvertToPrecScale(new SqlDecimal(fraction), 38, FractionDigits));
    }
}
