// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Data;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The comparisons of a string with a stored DV_DATE, DV_TIME or DV_DURATION by the value each names. Every one is a
/// number, negative, zero or positive, compared with 0: NULL, which matches nothing, when the two have no definite order.
/// </summary>
/// <remarks>
/// Each is a subquery over one row that derives the value step by step. The first step is NULL for a value of any other
/// type, so a refusal can only be raised for the type itself, whatever order the plan evaluates the steps in. The answer
/// over a time or a duration is an aggregate of its one or few rows because SQL Server copies every step into the next one
/// that names it, which grows past what it can compile, but it never copies through an aggregate.
/// </remarks>
internal sealed partial class AqlSqlCompiler
{
    private const string NotDigits = "N'%[^0-9]%'";

    /// <summary>The most characters of a stored DV_DATE, DV_TIME or DV_DURATION that a comparison reads.</summary>
    private const int MaxStoredLength = 1000;

    // What a refusal over an aggregate names in place of the stored value, which it could not read there.
    private const string Counted = "CONVERT(nvarchar(10), COUNT(x2.v))";

    private static readonly AqlTextOwners[] TemporalOwners = [AqlTextOwners.Date, AqlTextOwners.Time, AqlTextOwners.Duration];

    /// <summary>
    /// The comparison of a stored value of the one type <paramref name="owner"/>; null when <paramref name="text"/> does not
    /// name a value of that type.
    /// </summary>
    private static string? TemporalComparison(ref LoweringState state, ValueRef reference, AqlTextOwners owner, AqlComparisonOperator op, string text)
    {
        string? order = owner switch
        {
            AqlTextOwners.Date => DateOrder(ref state, reference, text),
            AqlTextOwners.Time => TimeOrder(ref state, reference, text),
            _ => DurationOrder(ref state, reference, text),
        };
        string rmType = owner switch
        {
            AqlTextOwners.Date => "DV_DATE",
            AqlTextOwners.Time => "DV_TIME",
            _ => "DV_DURATION",
        };

        // The type is tested outside the subquery too, so that SQL Server does not run it for the rows of another type.
        return order is null ? null : $"CASE WHEN {reference.T} = {JsonString} AND {reference.R} = N'{rmType}' THEN ({order}) END {Symbol(op)} 0";
    }

    private static string OtherTypeRefusal(AqlTextOwners owner) => owner switch
    {
        AqlTextOwners.Date => "A string compared with a DV_DATE is not a valid openEHR date.",
        AqlTextOwners.Time => "A string compared with a DV_TIME is not a valid openEHR time of at most seven fractional-second digits.",
        _ => "A string compared with a DV_DURATION is not a valid openEHR duration.",
    };

    // Bounded because SQL Server's string functions are many times slower on nvarchar(max). Longer text is refused. The
    // steps below at most double the text and add a few characters, so what they build stays within nvarchar(4000), past
    // which SQL Server would cut it without an error.
    private static string StoredText(ValueRef reference, string rmType) =>
        $"(VALUES (CASE WHEN {reference.T} = {JsonString} AND {reference.R} = N'{rmType}' "
        + $"THEN CASE WHEN DATALENGTH({reference.V}) <= {2 * MaxStoredLength} THEN CONVERT(nvarchar(4000), {reference.V}) ELSE N'?' END END COLLATE {Bin2})) AS x0(v)";

    /// <summary>
    /// Dates of one precision compare by value. Of two precisions, the longer digits either differ within the shorter ones,
    /// which decides the order, or lie inside the period they name, which has none.
    /// </summary>
    private static string? DateOrder(ref LoweringState state, ValueRef reference, string text)
    {
        if (!Iso8601Date.TryParse(text, out _))
        {
            return null;
        }

        string p = Text(ref state, text.Replace("-", string.Empty, StringComparison.Ordinal));
        string prefix = $"LEFT(x1.d, LEN({p}))";
        string other = $"LEFT({p}, LEN(x1.d)) COLLATE {Bin2}";
        const string Year = TwoDigits + TwoDigits;
        string shape = string.Join(" OR ", new[] { Year, $"{Year}-{TwoDigits}", $"{Year}-{TwoDigits}-{TwoDigits}", Year + TwoDigits, Year + TwoDigits + TwoDigits }
            .Select(form => $"x0.v LIKE N'{form}'"));

        // Year 0000 is outside SQL's dates; it is a leap year, as 2000 is.
        return "SELECT CASE WHEN x0.v IS NULL THEN NULL "
            + $"WHEN NOT ({shape}) OR TRY_CONVERT(date, CASE WHEN x1.d LIKE N'0000%' THEN STUFF(LEFT(x1.d + N'0101', 8), 1, 4, N'2000') ELSE LEFT(x1.d + N'0101', 8) END, 112) IS NULL "
            + $"THEN CONVERT(int, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Date, "x0.v")}) "
            + $"WHEN {prefix} < {other} THEN -1 WHEN {prefix} > {other} THEN 1 WHEN LEN(x1.d) = LEN({p}) THEN 0 END "
            + $"FROM {StoredText(reference, "DV_DATE")} CROSS APPLY (VALUES (REPLACE(x0.v, N'-', N''))) AS x1(d)";
    }

    /// <summary>
    /// Times compare as stretches of one day: equal when they are the same stretch, ordered when one ends before the other
    /// begins. A time with an offset has no order against one without.
    /// </summary>
    private static string? TimeOrder(ref LoweringState state, ValueRef reference, string text)
    {
        if (AqlTimeOfDay.Read(text) is not { } operand)
        {
            return null;
        }

        string start = AddParameter(ref state, SqlDbType.BigInt, operand.Start);
        string end = AddParameter(ref state, SqlDbType.BigInt, operand.Start + operand.Length);
        const string Minute = TwoDigits + ":" + TwoDigits;
        const string Second = Minute + ":" + TwoDigits;
        // LIKE, because = and IN ignore trailing spaces. The zone starts at its sign or Z, so it is never only spaces.
        string valid = $"(x2.clock LIKE N'{TwoDigits}' OR x2.clock LIKE N'{Minute}' OR x2.clock LIKE N'{Second}' "
            + $"OR (x2.clock LIKE N'{Second}.[0-9]%' AND SUBSTRING(x2.clock, 10, DATALENGTH(x2.clock)) NOT LIKE {NotDigits})) "
            + "AND x3.h <= 23 AND x3.m <= 59 AND x3.s <= 60 "
            + $"AND (x2.zone = N'' OR x2.zone LIKE N'Z' OR (x2.zone LIKE N'{ColonOffset}' AND x3.om <= 59 AND x3.oh * 60 + x3.om <= 840))";
        return "SELECT CASE WHEN COUNT(x2.v) = 0 THEN NULL "
            + $"WHEN COUNT(x4.a) = 0 THEN CONVERT(int, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Time, Counted)}) "
            + $"WHEN MAX(x4.excess) = 1 THEN CONVERT(int, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.TimePrecision, Counted)}) "
            + $"WHEN MAX(x4.zoned) = {(operand.HasOffset ? "0" : "1")} THEN NULL "
            + $"WHEN MAX(x4.a) = {start} AND MAX(x4.a + x4.n) = {end} THEN 0 WHEN MAX(x4.a + x4.n) <= {start} THEN -1 WHEN MAX(x4.a) >= {end} THEN 1 END "
            + $"FROM (SELECT MAX(x0.v) AS v, MAX(LEFT(x0.v, x1.z - 1)) AS clock, MAX(SUBSTRING(x0.v, x1.z, 4000)) AS zone FROM {StoredText(reference, "DV_TIME")} "
            + "CROSS APPLY (VALUES (PATINDEX(N'%[-+Z]%', x0.v + N'Z'))) AS x1(z)) AS x2 "
            + "CROSS APPLY (VALUES (TRY_CONVERT(int, LEFT(x2.clock, 2)), TRY_CONVERT(int, SUBSTRING(x2.clock, 4, 2)), TRY_CONVERT(int, SUBSTRING(x2.clock, 7, 2)), "
            + "TRY_CONVERT(int, LEFT(SUBSTRING(x2.clock, 10, 7) + N'0000000', 7)), TRY_CONVERT(int, SUBSTRING(x2.zone, 2, 2)), TRY_CONVERT(int, SUBSTRING(x2.zone, 5, 2)))) AS x3(h, m, s, f, oh, om) "
            + $"CROSS APPLY (VALUES (CASE WHEN {valid} THEN ((x3.h * 60 + x3.m - CASE WHEN x2.zone LIKE N'-%' THEN -1 ELSE 1 END * (x3.oh * 60 + x3.om)) * 60 + x3.s) "
            + $"* CONVERT(bigint, {TimeSpan.TicksPerSecond}) + x3.f END, "
            + $"CASE DATALENGTH(x2.clock) / 2 WHEN 2 THEN {TimeSpan.TicksPerHour} WHEN 5 THEN {TimeSpan.TicksPerMinute} ELSE 1 END, "
            + "CASE WHEN x2.zone = N'' THEN 0 ELSE 1 END, "
            + "CASE WHEN SUBSTRING(x2.clock, 17, DATALENGTH(x2.clock)) LIKE N'%[^0]%' THEN 1 ELSE 0 END)) AS x4(a, n, zoned, excess)";
    }

    /// <summary>
    /// Durations compare by the openEHR <c>to_seconds</c>, whole seconds first and then the fraction; see
    /// <see cref="AqlDurationSeconds"/>.
    /// </summary>
    private static string? DurationOrder(ref LoweringState state, ValueRef reference, string text)
    {
        if (AqlDurationSeconds.Read(text) is not { } operand)
        {
            return null;
        }

        string whole = AddParameter(ref state, SqlDbType.Decimal, operand.Whole);
        string fraction = AddParameter(ref state, SqlDbType.Decimal, operand.Fraction);

        // One row per designator present, and P for every duration so that there is always a row. The dot stands for the
        // whole seconds and S for their fraction, so "6S" is read as "6.S".
        string units = $"CROSS APPLY (VALUES (N'Y', x2.d, {AqlDurationSeconds.SecondsPerYear}), (N'M', x2.d, {AqlDurationSeconds.SecondsPerMonth}), (N'W', x2.d, 604800), (N'D', x2.d, 86400), "
            + "(N'H', x2.c, 3600), (N'M', x2.c, 60), (N'.', x2.c, 1), (N'S', x2.c, 0), (N'P', N'P', 0)) AS x3(u, part, weight) ";
        const string Number = "CASE WHEN x3.u = N'P' THEN 0 WHEN x3.u = N'S' OR x5.n = N'' THEN NULL WHEN x3.u = N'.' THEN TRY_CONVERT(decimal(30, 0), x5.n) "
            + "ELSE TRY_CONVERT(int, x5.n) * CONVERT(decimal(30, 0), x3.weight) END";
        string fractionNumber = $"CASE WHEN x3.u = N'S' AND SUBSTRING(x5.n, {AqlDurationSeconds.FractionDigits + 1}, DATALENGTH(x5.n)) NOT LIKE N'%[^0]%' "
            + $"THEN TRY_CONVERT(decimal(38, {AqlDurationSeconds.FractionDigits}), N'0.' + LEFT(x5.n, {AqlDurationSeconds.FractionDigits}) + N'0') END";

        // Negated, not multiplied: a product with the sign would lose the last decimal places.
        const string SignedFraction = "ISNULL(MAX(CASE WHEN x2.n < 0 THEN -x6.f ELSE x6.f END), 0)";

        // The designators and the digits right before them cover the whole text once and in order, or it is no duration. A
        // separator is one of the designators here, so it must not be the last.
        const string Ordered = "MAX(x2.v) NOT LIKE N'%[T.,]' AND MAX(x2.v) NOT LIKE N'%[.,]S' AND MAX(x2.d) NOT LIKE N'%[MWD]%Y%' AND MAX(x2.d) NOT LIKE N'%[WD]%M%' AND MAX(x2.d) NOT LIKE N'%D%W%' "
            + "AND MAX(x2.c) NOT LIKE N'%[M.S]%H%' AND MAX(x2.c) NOT LIKE N'%[.S]%M%'";
        return "SELECT CASE WHEN COUNT(x2.v) = 0 THEN NULL "
            + "WHEN COUNT(*) = 1 OR COUNT(*) <> COUNT(x6.w) + COUNT(x6.f) OR SUM(DATALENGTH(x5.n) + 2) <> 2 + MAX(DATALENGTH(x2.d) + DATALENGTH(x2.c)) "
            + $"OR NOT ({Ordered}) "
            + $"THEN CONVERT(int, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Duration, Counted)}) "
            + $"WHEN SUM(x2.n * x6.w) < {whole} THEN -1 WHEN SUM(x2.n * x6.w) > {whole} THEN 1 "
            + $"WHEN {SignedFraction} < {fraction} THEN -1 WHEN {SignedFraction} > {fraction} THEN 1 ELSE 0 END "
            + $"FROM (SELECT MAX(x0.v) AS v, MAX(x1.n) AS n, MAX(x2.d) AS d, MAX(x2.c) AS c FROM {StoredText(reference, "DV_DURATION")} "
            + "CROSS APPLY (VALUES (CASE WHEN x0.v LIKE N'-%' THEN -1 ELSE 1 END, "
            + "CASE WHEN x0.v LIKE N'P%' THEN SUBSTRING(x0.v, 2, DATALENGTH(x0.v)) WHEN x0.v LIKE N'-P%' THEN SUBSTRING(x0.v, 3, DATALENGTH(x0.v)) END)) AS x1(n, b) "
            + "CROSS APPLY (VALUES (LEFT(x1.b, CHARINDEX(N'T', x1.b + N'T') - 1), "
            + "REPLACE(REPLACE(SUBSTRING(x1.b, CHARINDEX(N'T', x1.b + N'T') + 1, DATALENGTH(x1.b)), N',', N'.'), N'S', CASE WHEN x0.v LIKE N'%[.,]%' THEN N'S' ELSE N'.S' END))) AS x2(d, c)) AS x2 "
            + units
            + "CROSS APPLY (SELECT NULLIF(CHARINDEX(x3.u, x3.part), 0) AS at WHERE CHARINDEX(x3.u, x3.part) > 0) AS x4 "
            + $"CROSS APPLY (VALUES (RIGHT(LEFT(x3.part, x4.at - 1), PATINDEX({NotDigits}, REVERSE(LEFT(x3.part, x4.at - 1)) + N'x') - 1))) AS x5(n) "
            + $"CROSS APPLY (VALUES ({Number}, {fractionNumber})) AS x6(w, f)";
    }
}
