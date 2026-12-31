// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The in-database refusal for a stored value the executor cannot compare, order or aggregate exactly.
/// </summary>
/// <remarks>
/// Whether a stored value is supported is only known per value, in the database. The compiled statement raises SQL
/// error 245 from a branch guarded by the value's type, naming a fixed code in the message; the executor reads the
/// code back and reports <see cref="AqlExecutionResult.NotSupported"/>. One out-of-domain value therefore fails
/// the whole query: the alternative is a wrong order or a rounded value. Both sides of this convention live here.
/// </remarks>
internal static class AqlUnsupportedValue
{
    private const string Marker = "AQL_UNSUPPORTED:";
    private const int ConversionError = 245;

    /// <summary>A stored number outside the exact domain: exponent form, over 18 decimal places or beyond 1e20.</summary>
    public const string Number = "number";

    /// <summary>A stored date-time without a complete instant (date, time with seconds, and an offset).</summary>
    public const string Instant = "instant";

    /// <summary>A stored offset-bearing date-time with a nonzero digit past the seventh fractional-second one.</summary>
    public const string InstantPrecision = "instant_precision";

    /// <summary>A stored offset-bearing date-time whose seconds are 60 and whose next second is outside SQL's date-time range.</summary>
    public const string InstantRange = "instant_range";

    /// <summary>A stored offset-bearing date-time that the executor cannot convert exactly to an instant.</summary>
    public const string InstantInvalid = "instant_invalid";

    /// <summary>A stored DV_DATE that is no date.</summary>
    public const string Date = "date";

    /// <summary>A stored DV_TIME that is no time, or is written with a comma, in compact form or with an offset without a colon.</summary>
    public const string Time = "time";

    /// <summary>A stored DV_TIME with a nonzero digit past the seventh fractional-second one.</summary>
    public const string TimePrecision = "time_precision";

    /// <summary>A stored DV_DURATION that is no duration.</summary>
    public const string Duration = "duration";

    /// <summary>A stored DV_DATE, DV_TIME or DV_DURATION to order or aggregate.</summary>
    public const string Partial = "partial";

    /// <summary>A stored object or array among the values ORDER BY sorts.</summary>
    public const string StructuredOrder = "structured_order";

    /// <summary>MOD by zero, which has no result.</summary>
    public const string DivisionByZero = "division_by_zero";

    /// <summary>A function result that leaves the exact domain below 1e20, such as CEIL of 99999999999999999999.5.</summary>
    public const string NumberRange = "number_range";

    /// <summary>A SUBSTRING position or length that is not an integer, or a negative length.</summary>
    public const string SubstringArgument = "substring_argument";

    /// <summary>A CONTAINS or POSITION search string longer than SQL Server can search for.</summary>
    public const string SearchLength = "search_length";

    /// <summary>
    /// A SQL expression that raises the refusal for <paramref name="code"/>. <paramref name="valueSql"/> is
    /// referenced only so the optimizer cannot fold the expression away. Place it in a <c>CASE</c> branch that only
    /// the unsupported values reach.
    /// </summary>
    public static string Raise(string code, string valueSql) =>
        $"CONVERT(nvarchar(max), CONVERT(int, N'{Marker}{code}:' + ISNULL(LEFT({valueSql}, 0), N'')))";

    /// <summary>Whether <paramref name="sql"/> holds an expression that <see cref="Raise"/> made.</summary>
    public static bool CanRaise(string sql) => sql.Contains(Marker, StringComparison.Ordinal);

    /// <summary>
    /// Maps a SQL exception raised by <see cref="Raise"/> to the refusal reported to the caller, whose text is fixed per
    /// code and never holds the stored value.
    /// </summary>
    public static bool TryGetRefusal(SqlException exception, [NotNullWhen(true)] out AqlExecutionResult.NotSupported? refusal)
    {
        refusal = null;
        if (exception.Number != ConversionError)
        {
            return false;
        }

        int start = exception.Message.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return false;
        }

        string rest = exception.Message[(start + Marker.Length)..];
        string code = rest[..Math.Max(0, rest.IndexOf(':', StringComparison.Ordinal))];
        string? reason = code switch
        {
            Number => "A stored number cannot be compared, ordered or aggregated exactly: it is written in exponent form, "
                + "has more than 18 decimal places or is not below 1e20. Exact decimal comparison is the only one offered.",
            Instant => "ORDER BY and MIN/MAX over DV_DATE_TIME need a complete instant: a date, a time with seconds and an offset "
                + "such as Z or +01:00. A stored value without one has no chronological order the executor can apply exactly.",
            InstantPrecision => "A stored DV_DATE_TIME exceeds SQL's fractional-second precision. Chronological comparisons, "
                + "ORDER BY and MIN/MAX support at most seven fractional-second digits, not counting trailing zeros.",
            InstantRange => "A stored DV_DATE_TIME with a leap second (seconds 60) names a next second beyond SQL's date-time range, "
                + "so it cannot be compared chronologically, ordered or aggregated exactly.",
            InstantInvalid => "A stored DV_DATE_TIME with an offset cannot be converted exactly by the SQL executor, "
                + "so it cannot be compared chronologically, ordered or aggregated exactly.",
            Date => "A stored DV_DATE is not a valid openEHR date, so it cannot be compared.",
            Time => "A stored DV_TIME cannot be compared: it is not a valid openEHR time, it is written with a decimal comma, "
                + "in compact form such as 100000 or with an offset that is not Z or ±hh:mm, or it is longer than 1,000 characters.",
            TimePrecision => "A stored DV_TIME exceeds the precision of 100 nanoseconds that comparisons support: at most seven "
                + "fractional-second digits, not counting trailing zeros.",
            Duration => "A stored DV_DURATION cannot be compared: it is not a valid openEHR duration, or it is longer than 1,000 characters.",
            Partial => "ORDER BY and MIN/MAX over DV_DATE, DV_TIME and DV_DURATION values are not supported: "
                + "a partial or relative value has no chronological order the executor can apply exactly.",
            StructuredOrder => "ORDER BY matched a structured value, which has no order among the other values of its path; "
                + "use a scalar path inside it, or exclude it from the query.",
            DivisionByZero => "MOD by zero has no result.",
            NumberRange => "A function result is not below 1e20 in magnitude, so it cannot be returned exactly.",
            SubstringArgument => "SUBSTRING takes an integer position and a non-negative integer length.",
            SearchLength => "CONTAINS and POSITION search for at most 4000 UTF-16 code units; a longer search string is not supported.",
            _ => null,
        };
        if (reason is null)
        {
            return false;
        }

        // Only this code belongs to one feature: the others are raised by comparisons, sorts and functions alike.
        AqlUnsupportedReason reasonCode = ReasonCodeOf(code);
        refusal = code == StructuredOrder
            ? new AqlExecutionResult.NotSupported(reason) { ReasonCode = reasonCode, Feature = AqlFeature.OrderBy, IsFeaturePublic = true }
            : new AqlExecutionResult.NotSupported(reason) { ReasonCode = reasonCode };
        return true;
    }

    private static AqlUnsupportedReason ReasonCodeOf(string code) => code switch
    {
        StructuredOrder => AqlUnsupportedReason.StructuredValue,
        DivisionByZero or NumberRange => AqlUnsupportedReason.Calculation,
        SubstringArgument or SearchLength => AqlUnsupportedReason.Function,
        _ => AqlUnsupportedReason.StoredValue,
    };
}
