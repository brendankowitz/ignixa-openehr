// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The SQL fragments that give stored scalars an exact comparison, ordering and extremum: numbers as exact
/// decimals, text by code unit, and RM date-times by instant. Every fragment is fixed text over generated aliases.
/// </summary>
/// <remarks>
/// <para>
/// A stored number is converted only when the conversion is exact; anything else raises
/// <see cref="AqlUnsupportedValue.Number"/>. Text is ordered by a prefix-free key whose binary order is the
/// ordinal order of the string: each NUL becomes SOH SOH, each SOH becomes SOH STX, and a terminal NUL ends the key,
/// so a string sorts before its extensions and SQL's padding of the shorter operand never decides a comparison.
/// An instant key is the UTC time at 100 ns (fixed 27 chars) followed by the text key of the stored lexeme, so
/// equal instants fall back to text order and the stored lexeme can be read back from the key.
/// </para>
/// </remarks>
internal sealed partial class AqlSqlCompiler
{
    /// <summary>Length of the fixed-width UTC prefix of an instant key (<c>yyyy-mm-dd hh:mi:ss.fffffff</c>).</summary>
    internal const int InstantKeyPrefixLength = 27;

    /// <summary>The SQL type of an exact stored number.</summary>
    internal const string ExactNumberType = NumberText;

    private const string DateTimeType = "N'DV_DATE_TIME'";
    private const string PartialTypes = "(N'DV_DATE', N'DV_TIME', N'DV_DURATION')";

    // JSON type codes reported by OPENJSON.
    private const string JsonString = "1";
    private const string JsonNumber = "2";
    private const string JsonStructured = "(4, 5)"; // An array, an object.

    /// <summary>The ordinal text key of <paramref name="v"/>; its binary order is the code unit order of the string.</summary>
    private static string TextKey(string v) =>
        $"(REPLACE(REPLACE({v} COLLATE {Bin2}, NCHAR(1), NCHAR(1) + NCHAR(2)), NCHAR(0), NCHAR(1) + NCHAR(1)) + NCHAR(0))";

    /// <summary>The exact decimal of a stored JSON number (NULL for other types); raises for a value that is not exact.</summary>
    private static string ExactNumber(ValueRef reference)
    {
        string v = reference.V;
        return $"(CASE WHEN {reference.T} = {JsonNumber} THEN CASE WHEN {ExactNumberLexeme(v)} THEN CONVERT({NumberText}, {v}) "
            + $"ELSE CONVERT({NumberText}, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Number, v)}) END END)";
    }

    /// <summary>
    /// The predicate that the JSON number lexeme <paramref name="v"/> converts to <c>decimal(38, 18)</c> without
    /// rounding: no exponent, at most 20 integer digits, and no nonzero digit past the 18th fractional one. The query
    /// fallback and the stored numeric facts both classify with it, so a number has one meaning in both.
    /// </summary>
    internal static string ExactNumberLexeme(string v) =>
        $"{v} COLLATE {Bin2} NOT LIKE N'%[eE]%' AND TRY_CONVERT({NumberText}, {v}) IS NOT NULL "
        + $"AND (CHARINDEX(N'.', {v}) = 0 OR SUBSTRING({v}, CHARINDEX(N'.', {v}) + 19, LEN({v})) COLLATE {Bin2} NOT LIKE N'%[^0]%')";

    /// <summary>
    /// The identity of the JSON number lexeme <paramref name="v"/> by value: its sign, its significant digits and the
    /// power of ten they are multiplied by (<c>-1.50e2</c> is <c>-15E1</c>), or <c>0</c>. It is textual, so it is exact for
    /// any number, including those <see cref="ExactNumber"/> refuses; only an exponent beyond 30 digits raises.
    /// </summary>
    private static string NumberKey(string v)
    {
        string exponentAt = $"PATINDEX(N'%[eE]%', {v} + N'e')";
        string mantissa = $"LEFT({v}, {exponentAt} - 1)";
        string exponent = $"TRY_CONVERT(decimal(30, 0), ISNULL(NULLIF(SUBSTRING({v}, {exponentAt} + 1, DATALENGTH({v})), N''), N'0'))";

        // The digits with each zero as a space, so trimming spaces trims zeros.
        string digits = $"REPLACE(REPLACE(REPLACE({mantissa}, N'-', N''), N'.', N''), N'0', N' ')";
        string significant = $"REPLACE(LTRIM(RTRIM({digits})), N' ', N'0')";
        string fractionBytes = $"DATALENGTH(SUBSTRING({mantissa}, CHARINDEX(N'.', {mantissa} + N'.') + 1, DATALENGTH({v})))";
        string trailingZeroBytes = $"(DATALENGTH({digits}) - DATALENGTH(RTRIM({digits})))";
        return $"(CASE WHEN {significant} = N'' THEN N'0' ELSE CONCAT(CASE WHEN LEFT({v}, 1) = N'-' THEN N'-' END, {significant}, N'E', "
            + $"ISNULL({exponent}, CONVERT(decimal(30, 0), {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Number, v)})) "
            + $"+ ({trailingZeroBytes} - {fractionBytes}) / 2) END)";
    }

    private static string IsInstantType(ValueRef reference) => $"{reference.R} = {DateTimeType}";

    private static string IsTextual(ValueRef reference) =>
        $"{reference.T} = {JsonString} AND ISNULL({reference.R}, N'') <> {DateTimeType}";

    private static string IsPartial(ValueRef reference) => $"{reference.R} IN {PartialTypes}";

    /// <summary>
    /// A seconds field of exactly 60 in an extended canonical date-time (<c>yyyy-MM-ddTHH:mm:60</c>), followed by a
    /// fraction or an offset. The rest of the lexeme is validated by converting it with the seconds at 59.
    /// </summary>
    private const string LeapSecondShape = "N'[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:60[-+.Z]%'";

    /// <summary>The first second whose successor overflows <c>datetimeoffset</c>: as a UTC instant and as a local time.</summary>
    private const string LeapSecondUtcLimit = "CONVERT(datetimeoffset(7), N'9999-12-31T23:59:59Z', 127)";

    private const string LeapSecondLocalLimit = "CONVERT(datetime2(7), N'9999-12-31T23:59:59', 126)";

    private const string TwoDigits = "[0-9][0-9]";
    private const string ExtendedHour = TwoDigits + TwoDigits + "-" + TwoDigits + "-" + TwoDigits + "T" + TwoDigits;
    private const string CompactHour = TwoDigits + TwoDigits + TwoDigits + TwoDigits + "T" + TwoDigits;
    private const string HourOffset = "[-+]" + TwoDigits;
    private const string CompactOffset = HourOffset + TwoDigits;
    private const string ColonOffset = HourOffset + ":" + TwoDigits;

    private static readonly string[] MissingSecondsTimes = [ExtendedHour, ExtendedHour + ":" + TwoDigits, CompactHour, CompactHour + TwoDigits];
    private static readonly string[] MissingSecondsOffsets = ["Z", ColonOffset, HourOffset, CompactOffset];

    /// <summary>Only a whole hour or hour-minute ISO shape with an offset stays unmatched rather than refused.</summary>
    private static string MissingSecondsShape(string v) =>
        string.Join(" OR ", MissingSecondsTimes.SelectMany(time =>
            MissingSecondsOffsets.Select(offset => $"{v} COLLATE {Bin2} LIKE N'{time}{offset}'")));

    // Require a time before the short suffix so a date's own hyphens are not mistaken for an offset.
    private static string ShortOffsetShape(string v) =>
        $"({v} COLLATE {Bin2} LIKE N'%T{TwoDigits}%{HourOffset}' OR {v} COLLATE {Bin2} LIKE N'%T{TwoDigits}%{CompactOffset}')";

    /// <summary>
    /// The instant of a stored offset-bearing date-time. Offsetless and incomplete forms yield NULL. Zeros past the
    /// seventh fractional digit name the same instant and are dropped before conversion; any other digit there raises
    /// rather than being rounded away. Short offsets on complete values are recognized but not converted.
    /// A canonical <c>:60</c> is the next second with its fraction and offset kept. Other offset-bearing values that
    /// cannot be converted raise rather than being treated as absent.
    /// </summary>
    private static string ExactStoredInstant(string v)
    {
        string shortOffset = ShortOffsetShape(v);
        string longFraction = $"{v} COLLATE {Bin2} LIKE N'%.[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]%'";
        string excess = $"SUBSTRING({v}, CHARINDEX(N'.', {v}) + 8, DATALENGTH({v})) COLLATE {Bin2}";
        string excessEnd = $"PATINDEX(N'%[^0]%', {excess})";
        string normalized = $"(CASE WHEN {longFraction} THEN STUFF({v}, CHARINDEX(N'.', {v}) + 8, {excessEnd} - 1, N'') ELSE {v} END)";
        return $"(CASE WHEN {OffsetShape(v)} OR {shortOffset} THEN CASE WHEN {MissingSecondsShape(v)} THEN NULL "
            + $"WHEN {longFraction} AND SUBSTRING({excess}, {excessEnd}, 1) LIKE N'[1-9]' THEN "
            + $"CONVERT(datetimeoffset(7), {AqlUnsupportedValue.Raise(AqlUnsupportedValue.InstantPrecision, v)}) "
            + $"WHEN {shortOffset} THEN {InvalidInstant(v)} "
            + $"WHEN {v} COLLATE {Bin2} LIKE {LeapSecondShape} THEN {LeapSecondInstant(v, normalized)} "
            + $"ELSE COALESCE(TRY_CONVERT(datetimeoffset(7), {normalized}, 127), {InvalidInstant(v)}) END END)";
    }

    private static string InvalidInstant(string v) =>
        $"CONVERT(datetimeoffset(7), {AqlUnsupportedValue.Raise(AqlUnsupportedValue.InstantInvalid, v)})";

    /// <summary>
    /// The next second after the stored <c>:60</c> lexeme <paramref name="v"/>, parsed as <c>:59</c> and advanced by one
    /// second; <paramref name="normalized"/> is the lexeme with at most seven fractional digits. Raises when it is not an instant at :59, and when the next second leaves SQL's range, in UTC or
    /// in local time, so the addition never overflows.
    /// </summary>
    private static string LeapSecondInstant(string v, string normalized)
    {
        string basis = $"TRY_CONVERT(datetimeoffset(7), STUFF({normalized}, 18, 2, N'59'), 127)";
        return $"(CASE WHEN {basis} IS NULL THEN {InvalidInstant(v)} "
            + $"WHEN {basis} >= {LeapSecondUtcLimit} OR CONVERT(datetime2(7), {basis}) >= {LeapSecondLocalLimit} "
            + $"THEN CONVERT(datetimeoffset(7), {AqlUnsupportedValue.Raise(AqlUnsupportedValue.InstantRange, v)}) "
            + $"ELSE DATEADD(SECOND, 1, {basis}) END)";
    }

    /// <summary>
    /// The chronological key of a stored DV_DATE_TIME: UTC at 100 ns, then the text key of the lexeme. Raises when the
    /// lexeme is not a complete instant with an offset.
    /// </summary>
    private static string InstantKey(ValueRef reference)
    {
        string v = reference.V;
        string instant = ExactStoredInstant(v);
        string complete = $"YEAR({instant}) BETWEEN 2 AND 9998";
        return $"(CASE WHEN {complete} THEN CONVERT(nvarchar({InstantKeyPrefixLength}), CONVERT(datetime2(7), SWITCHOFFSET({instant}, 0)), 121) + {TextKey(v)} "
            + $"ELSE {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Instant, v)} END)";
    }

    /// <summary>The ordering key of a string-typed value: chronological for DV_DATE_TIME, ordinal otherwise.</summary>
    private static string StringOrderKey(ValueRef reference) =>
        $"(CASE WHEN {reference.T} = {JsonString} AND {IsInstantType(reference)} THEN {InstantKey(reference)} "
        + $"WHEN {reference.T} = {JsonString} AND {IsPartial(reference)} THEN {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Partial, reference.V)} "
        + $"ELSE {TextKey(reference.V)} END) COLLATE {Bin2}";

    /// <summary>
    /// The ORDER BY terms of one value, major to minor: type, exact number, text-or-instant class, then the key.
    /// Missing sorts first and equal values break ties by their text.
    /// </summary>
    private static string OrderKey(ValueRef reference, string direction) =>
        $"{reference.T} {direction}, {ExactNumber(reference)} {direction}, "
        + $"CASE WHEN {reference.T} = {JsonString} AND {IsInstantType(reference)} THEN 1 ELSE 0 END {direction}, "
        + $"{StringOrderKey(reference)} {direction}";

    /// <summary>
    /// 1 on every row when any row of the sorted set holds a stored object or array in one of <paramref name="types"/>, the
    /// type codes of the sort keys that may hold one; otherwise 0.
    /// </summary>
    /// <remarks>
    /// An aggregate over the whole set rather than a test of each row, which would make the refusal depend on the plan: SQL
    /// Server may compute a row's sort key before a later join drops that row, but not a window aggregate, which is over the
    /// rows left by FROM, WHERE and GROUP BY and is computed before any row is skipped or taken.
    /// </remarks>
    private static string HoldsStructured(IEnumerable<string> types) =>
        $"MAX(CASE WHEN {string.Join(" OR ", types.Select(t => $"{t} IN {JsonStructured}"))} THEN 1 ELSE 0 END) OVER ()";

    /// <summary>
    /// A leading ORDER BY term that refuses the sort when <paramref name="held"/>, from <see cref="HoldsStructured"/>, is 1.
    /// It is NULL on every row otherwise, so it never changes the order.
    /// </summary>
    private static string StructuredOrderGuard(string held) =>
        $"CASE WHEN {held} = 1 THEN CONVERT(int, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.StructuredOrder, $"CONVERT(nvarchar(1), {held})")}) END";

    /// <summary>A total order of a value by type and text that never refuses, for ties the query did not ask to order.</summary>
    private static string TieBreakKey(ValueRef reference) =>
        $"{reference.T} ASC, {TextKey(reference.V)} ASC";
}
