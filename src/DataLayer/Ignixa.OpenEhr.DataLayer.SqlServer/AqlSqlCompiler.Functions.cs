// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The AQL string, numeric and temporal built-in functions, as SELECT columns and as WHERE comparisons.
/// </summary>
/// <remarks>
/// <para>
/// Every call is typed when it compiles: text, an exact number in <c>decimal(38,18)</c> (the domain comparisons
/// use), or a boolean. An argument of the wrong type, a NULL literal or a date-time parameter is refused by name. A
/// path argument is read as the call's type, so a stored value of another type, like a missing one, is NULL and so
/// is the call. Arguments are let-bound (<c>(SELECT body FROM (SELECT arg AS x0, ...) AS q)</c>) wherever the body
/// reads them more than once, so the emitted statement grows linearly with nesting. SQL Server may still inline a
/// let-bound column at every reference while optimizing, so the work it does grows with the product of those reads
/// along each nesting path; <see cref="ArgumentReads"/> states them and <see cref="AqlSqlShapeBudget"/> bounds the product.
/// </para>
/// <para>
/// Strings count Unicode code points: lengths, positions and substrings use a supplementary-character collation, and
/// searches and concatenation compare code units in a binary collation, so no SQL collation folds case or accents.
/// A result the executor cannot give exactly (MOD by zero, a CEIL, FLOOR or ROUND that leaves the domain below 1e20, a
/// fractional or negative SUBSTRING bound, a search string over 4,000 code units) raises in the database through
/// <see cref="AqlUnsupportedValue"/>, so the whole query is not supported rather than rounded or truncated.
/// </para>
/// <para>
/// The clock is read once per compilation (<see cref="_now"/>) and bound as text, so every temporal call in one
/// query sees the same instant. A temporal call compared with a path is folded into that path's comparison with the
/// equivalent literal, so a DV_DATE_TIME compares chronologically; NOW and CURRENT_DATE_TIME compared with anything
/// else are refused, as text order is not instant order.
/// </para>
/// </remarks>
internal sealed partial class AqlSqlCompiler
{
    // Lengths, positions and substrings count a supplementary character as one: a _SC collation's semantics.
    private const string CodePoints = "Latin1_General_100_CI_AS_SC";

    // The largest integral magnitude below 1e20, the bound of the exact number domain.
    private const string MaxIntegral = "99999999999999999999";

    // CHARINDEX searches for at most 8,000 bytes.
    private const int MaxSearchBytes = 8000;

    // Past the end of the longest nvarchar(max), so a clamped start still takes nothing; SUBSTRING takes int bounds.
    private const string PastLongestText = "1073741825";
    private const string MaxSubstringLength = "2147483647";

    /// <summary>The type of a function result; the values are the JSON type codes the result carries as <c>t</c>.</summary>
    private enum FunctionType
    {
        Text = 1,
        Number = 2,
        Boolean = 3,
    }

    /// <summary>A lowered call or operand: SQL text and the AQL type it has (NULL when an argument is absent).</summary>
    private sealed record Typed(string Sql, FunctionType Type);

    /// <summary>Joins the chains of the paths inside a selected call, so WHERE leaves reuse the projected occurrence.</summary>
    private void JoinCallPaths(AqlFunctionCall call)
    {
        foreach (AqlOperand argument in call.Arguments)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            switch (argument)
            {
                case AqlIdentifiedPath path:
                    Projected(path);
                    break;
                case AqlFunctionCall nested:
                    JoinCallPaths(nested);
                    break;
            }
        }
    }

    /// <summary>
    /// A selected call as one value per row: an <c>OUTER APPLY</c> that yields exactly one row, so it never adds or
    /// removes rows, with the result as text (<c>v</c>) and its JSON type code (<c>t</c>) like a selected path.
    /// </summary>
    private ValueRef FunctionColumn(AqlFunctionCall call)
    {
        Typed typed = Call(call);
        string inner = NewAlias("y");
        string text = typed.Type switch
        {
            FunctionType.Text => $"{inner}.e",
            FunctionType.Number => $"CONVERT(nvarchar(48), {inner}.e)",
            _ => $"CASE {inner}.e WHEN 1 THEN N'true' WHEN 0 THEN N'false' END",
        };
        string alias = NewAlias("f");
        string code = ((int)typed.Type).ToString(CultureInfo.InvariantCulture);
        _joins.Add(
            $"OUTER APPLY (SELECT {text} AS v, CASE WHEN {inner}.e IS NULL THEN NULL ELSE {code} END AS t, {NoOwnerType} AS r "
            + $"FROM (SELECT {typed.Sql} AS e) AS {inner}) AS {alias}");
        return new ValueRef($"{alias}.v", $"{alias}.t", $"{alias}.r", ValueShape.Scalar, null);
    }

    /// <summary>
    /// A WHERE comparison with a call on at least one side, as "both sides are present, of the call's type, and
    /// compare". A path compared with a temporal call is the path's own comparison with the clock's literal.
    /// </summary>
    private string FunctionComparison(AqlFunctionComparison comparison)
    {
        // Put a call on the left; a path, when there is one, is then on the right.
        (AqlOperand left, AqlComparisonOperator op, AqlOperand right) = comparison.Left is AqlFunctionCall
            ? (comparison.Left, comparison.Operator, comparison.Right)
            : (comparison.Right, Mirror(comparison.Operator), comparison.Left);
        var call = (AqlFunctionCall)left;

        if (call.Arguments.IsEmpty && right is AqlIdentifiedPath path)
        {
            var literal = new AqlStringLiteral(Clock(call.Function), call.Position);
            return Comparison(path, Mirror(op), AqlScalar.FromLiteral(literal));
        }

        if (IsInstantClock(call) || right is AqlFunctionCall other && IsInstantClock(other))
        {
            throw new AqlNotSupportedException(
                "NOW() and CURRENT_DATE_TIME() can only be compared with a path, such as a DV_DATE_TIME value, which then compares as an instant; "
                + "as text, date-times do not order chronologically.");
        }

        Typed l = Call(call);
        Typed r = right switch
        {
            AqlFunctionCall rightCall => Call(rightCall),
            AqlIdentifiedPath rightPath => new Typed(As(Projected(rightPath), l.Type), l.Type),
            _ => Value(right, AqlFunctionCall.NameOf(call.Function) + " comparison"),
        };
        if (r.Type != l.Type)
        {
            throw new AqlNotSupportedException(
                $"{comparison} compares {Describe(l.Type)} with {Describe(r.Type)}; both sides of a function comparison must have the same type.");
        }

        string a = NewAlias("q");
        string lv = a + ".l";
        string rv = a + ".r";
        string test = l.Type switch
        {
            FunctionType.Number => $"{lv} {Symbol(op)} {rv}",
            FunctionType.Boolean when op is AqlComparisonOperator.Equal or AqlComparisonOperator.NotEqual => $"{lv} {Symbol(op)} {rv}",
            FunctionType.Boolean => throw new AqlNotSupportedException("A boolean can only be compared with = or !=."),
            _ => op switch
            {
                AqlComparisonOperator.Equal => TextEqual(lv, rv),
                AqlComparisonOperator.NotEqual => $"NOT ({TextEqual(lv, rv)})",
                _ => $"{TextKey(lv)} {Symbol(op)} {TextKey(rv)}",
            },
        };
        return $"EXISTS (SELECT 1 FROM (SELECT {l.Sql} AS l, {r.Sql} AS r) AS {a} WHERE {lv} IS NOT NULL AND {rv} IS NOT NULL AND {test})";
    }

    private static string TextEqual(string left, string right) =>
        $"{left} COLLATE {Bin2} = {right} COLLATE {Bin2} AND DATALENGTH({left}) = DATALENGTH({right})";

    private static AqlComparisonOperator Mirror(AqlComparisonOperator op) => op switch
    {
        AqlComparisonOperator.GreaterThan => AqlComparisonOperator.LessThan,
        AqlComparisonOperator.GreaterThanOrEqual => AqlComparisonOperator.LessThanOrEqual,
        AqlComparisonOperator.LessThan => AqlComparisonOperator.GreaterThan,
        AqlComparisonOperator.LessThanOrEqual => AqlComparisonOperator.GreaterThanOrEqual,
        _ => op,
    };

    private static bool IsInstantClock(AqlFunctionCall call) => call.Function is AqlFunction.Now or AqlFunction.CurrentDateTime;

    /// <summary>
    /// How many times the SQL of <paramref name="call"/> reads argument <paramref name="index"/> once SQL Server inlines
    /// its let-bound columns, including those of the derived tables inside the body (POSITION's <c>p.i</c>, bounded
    /// SUBSTRING's <c>m.s</c> and <c>m.e</c>). Keep it in step with the bodies in <see cref="Call"/>: the shape budget
    /// multiplies these counts along each nesting path, and an undercount lets a nested call past it.
    /// </summary>
    internal static int ArgumentReads(AqlFunctionCall call, int index) => call.Function switch
    {
        AqlFunction.Length or AqlFunction.Abs => 1,
        AqlFunction.Contains => index == 0 ? 2 : 5,
        AqlFunction.Position => index == 0 ? 6 : 4,
        AqlFunction.Substring when call.Arguments.Length == 3 => index switch { 0 => 3, 1 => 15, _ => 6 },
        AqlFunction.Substring => index == 0 ? 3 : 5,
        AqlFunction.Concat => call.Arguments.Length == 1 ? 1 : 2,

        // The separator is read once for the NULL test and once between each pair of values.
        AqlFunction.ConcatWs => index == 0 ? call.Arguments.Length - 1 : 2,
        AqlFunction.Mod or AqlFunction.Ceil or AqlFunction.Floor => 3,

        // ROUND's digits are bound once as a parameter; with 18 or more, or -21 or fewer, places the number is read once.
        AqlFunction.Round => index == 0 ? 3 : 1,

        // The clocks take no arguments; TERMINOLOGY is refused when it lowers.
        _ => 1,
    };

    /// <summary>Lowers one call; each function has its own explicit arm, so no function is emitted as another.</summary>
    private Typed Call(AqlFunctionCall call)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        string Text(int index) => Argument(call, index, FunctionType.Text);
        string Number(int index) => Argument(call, index, FunctionType.Number);
        IReadOnlyList<string> Texts() => [.. Enumerable.Range(0, call.Arguments.Length).Select(Text)];

        return call.Function switch
        {
            AqlFunction.Length => new(Length(Text(0)), FunctionType.Number),
            AqlFunction.Contains => new(Let([Text(0), Text(1)], x => ContainsBody(x[0], x[1])), FunctionType.Boolean),
            AqlFunction.Position => new(Let([Text(0), Text(1)], x => PositionBody(x[0], x[1])), FunctionType.Number),
            AqlFunction.Substring => new(Substring(call.Arguments.Length == 3 ? [Text(0), Number(1), Number(2)] : [Text(0), Number(1)]), FunctionType.Text),
            AqlFunction.Concat => new(Concat(Texts(), separator: false), FunctionType.Text),
            AqlFunction.ConcatWs => new(Concat(Texts(), separator: true), FunctionType.Text),
            AqlFunction.Abs => new($"ABS({Number(0)})", FunctionType.Number),
            AqlFunction.Mod => new(Let([Number(0), Number(1)], x =>
                $"CASE WHEN {x[0]} IS NULL OR {x[1]} IS NULL THEN NULL "
                + $"WHEN {x[1]} = 0 THEN CONVERT({NumberText}, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.DivisionByZero, x[0])}) "
                + $"ELSE CONVERT({NumberText}, {x[0]} % {x[1]}) END"), FunctionType.Number),
            AqlFunction.Ceil => new(Let([Number(0)], x =>
                $"CASE WHEN {x[0]} > {MaxIntegral} THEN {OutOfRange(x[0])} ELSE CONVERT({NumberText}, CEILING({x[0]})) END"), FunctionType.Number),
            AqlFunction.Floor => new(Let([Number(0)], x =>
                $"CASE WHEN {x[0]} < -{MaxIntegral} THEN {OutOfRange(x[0])} ELSE CONVERT({NumberText}, FLOOR({x[0]})) END"), FunctionType.Number),
            AqlFunction.Round => new(Round(Number(0), RoundDigits(call)), FunctionType.Number),
            AqlFunction.CurrentDate or AqlFunction.CurrentTime or AqlFunction.CurrentDateTime or AqlFunction.Now or AqlFunction.CurrentTimezone =>
                new(this.Text(Clock(call.Function)), FunctionType.Text),
            _ => throw new AqlNotSupportedException($"The function {AqlFunctionCall.NameOf(call.Function)} is not supported."),
        };
    }

    /// <summary>
    /// One argument, refused unless it has <paramref name="expected"/>: a path is read as that type (NULL when the
    /// stored value is missing or of another type), and a literal, parameter or nested call must already have it.
    /// </summary>
    private string Argument(AqlFunctionCall call, int index, FunctionType expected)
    {
        AqlOperand argument = call.Arguments[index];
        Typed typed = argument switch
        {
            AqlIdentifiedPath path => new(As(Projected(path), expected), expected),
            AqlFunctionCall nested => Call(nested),
            _ => Value(argument, AqlFunctionCall.NameOf(call.Function)),
        };
        if (typed.Type != expected)
        {
            throw new AqlNotSupportedException(
                $"{AqlFunctionCall.NameOf(call.Function)} argument {index + 1} must be {Describe(expected)}, but {argument} is {Describe(typed.Type)}.");
        }

        return typed.Sql;
    }

    /// <summary>A literal or parameter as a bound value of its own type; NULL and date-time parameters have no function type.</summary>
    private Typed Value(AqlOperand operand, string where)
    {
        if (operand is AqlNullLiteral)
        {
            throw new AqlNotSupportedException($"NULL is not a {where} argument: a function of NULL has no value to return.");
        }

        if (operand is AqlStringLiteral text)
        {
            // A string literal is text as written, even when it looks like a date.
            return new(Text(text.Value), FunctionType.Text);
        }

        AqlScalar scalar = operand switch
        {
            AqlLiteral literal => AqlScalar.FromLiteral(literal),
            AqlParameter parameter => AqlScalar.FromParameter(parameter.Name, _arguments),
            _ => throw new AqlNotSupportedException($"The operand {operand} is not supported."),
        };
        return scalar switch
        {
            AqlScalar.TextValue value => new(Text(value.Value), FunctionType.Text),
            AqlScalar.NumberValue number => new(Decimal(number.Value), FunctionType.Number),
            AqlScalar.BooleanValue boolean => new(Bit(boolean.Value), FunctionType.Boolean),
            _ => throw new AqlNotSupportedException(
                $"{operand} is a date-time; {where} takes text or numbers. Compare a date-time path with it directly instead."),
        };
    }

    /// <summary>A stored scalar read as <paramref name="type"/>: NULL when it is missing or has another JSON type.</summary>
    private static string As(ValueRef reference, FunctionType type) => type switch
    {
        FunctionType.Text => $"(CASE WHEN {reference.T} = {JsonString} THEN {reference.V} END)",
        FunctionType.Number => ExactNumber(reference),
        _ => $"(CASE WHEN {reference.T} = 3 THEN CASE WHEN {reference.V} COLLATE {Bin2} = N'true' THEN 1 ELSE 0 END END)",
    };

    private static string Describe(FunctionType type) => type switch
    {
        FunctionType.Text => "text",
        FunctionType.Number => "a number",
        _ => "a boolean",
    };

    /// <summary>
    /// Evaluates <paramref name="arguments"/> once and gives <paramref name="body"/> a column for each, so a body that
    /// reads an argument several times does not copy its SQL.
    /// </summary>
    private string Let(IReadOnlyList<string> arguments, Func<IReadOnlyList<string>, string> body)
    {
        string alias = NewAlias("q");
        string[] columns = [.. arguments.Select((_, i) => $"{alias}.x{i.ToString(CultureInfo.InvariantCulture)}")];
        string bindings = string.Join(", ", arguments.Select((sql, i) => $"{sql} AS x{i.ToString(CultureInfo.InvariantCulture)}"));
        return $"(SELECT {body(columns)} FROM (SELECT {bindings}) AS {alias})";
    }

    private static string Length(string text) =>
        $"CONVERT({NumberText}, LEN(({text} + N'.') COLLATE {CodePoints}) - 1)";

    private static string SearchTooLong(string needle) =>
        $"DATALENGTH({needle}) > {MaxSearchBytes.ToString(CultureInfo.InvariantCulture)}";

    private static string ContainsBody(string text, string needle) =>
        $"CASE WHEN {text} IS NULL OR {needle} IS NULL THEN NULL WHEN DATALENGTH({needle}) = 0 THEN 1 "
        + $"WHEN {SearchTooLong(needle)} THEN CONVERT(int, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.SearchLength, needle)}) "
        + $"WHEN CHARINDEX({needle} COLLATE {Bin2}, {text} COLLATE {Bin2}) > 0 THEN 1 ELSE 0 END";

    // CHARINDEX finds the code unit; the position is the code point count of the prefix before it, plus one.
    private string PositionBody(string needle, string text)
    {
        string p = NewAlias("p");
        return $"CASE WHEN {needle} IS NULL OR {text} IS NULL THEN NULL WHEN DATALENGTH({needle}) = 0 THEN CONVERT({NumberText}, 1) "
            + $"WHEN {SearchTooLong(needle)} THEN CONVERT({NumberText}, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.SearchLength, needle)}) "
            + $"ELSE (SELECT CONVERT({NumberText}, CASE WHEN {p}.i = 0 THEN 0 ELSE LEN((LEFT({text} COLLATE {Bin2}, {p}.i - 1) + N'.') COLLATE {CodePoints}) END) "
            + $"FROM (SELECT CHARINDEX({needle} COLLATE {Bin2}, {text} COLLATE {Bin2}) AS i) AS {p}) END";
    }

    /// <summary>
    /// The code points from <c>position</c> for <c>length</c> (or to the end), where positions before 1 count toward
    /// the length but take nothing: the SQL standard's substring over integers of any size. A fractional bound or a
    /// negative length has no meaning and raises.
    /// </summary>
    private string Substring(IReadOnlyList<string> arguments) => Let(arguments, x =>
    {
        bool bounded = x.Count == 3;
        string nulls = $"{x[0]} IS NULL OR {x[1]} IS NULL" + (bounded ? $" OR {x[2]} IS NULL" : string.Empty);
        string invalid = $"{x[1]} % 1 <> 0" + (bounded ? $" OR {x[2]} % 1 <> 0 OR {x[2]} < 0" : string.Empty);
        string text = $"{x[0]} COLLATE {CodePoints}";
        string taken;
        if (bounded)
        {
            // In decimal(38,0), so start + length cannot overflow; both are clamped to SQL's int bounds only when used.
            string m = NewAlias("m");
            taken = $"(SELECT CASE WHEN {m}.e <= {m}.s THEN N'' ELSE SUBSTRING({text}, "
                + $"CONVERT(int, CASE WHEN {m}.s > {PastLongestText} THEN {PastLongestText} ELSE {m}.s END), "
                + $"CONVERT(int, CASE WHEN {m}.e - {m}.s > {MaxSubstringLength} THEN {MaxSubstringLength} ELSE {m}.e - {m}.s END)) END "
                + $"FROM (SELECT CASE WHEN {x[1]} < 1 THEN CONVERT(decimal(38, 0), 1) ELSE CONVERT(decimal(38, 0), {x[1]}) END AS s, "
                + $"CONVERT(decimal(38, 0), {x[1]}) + CONVERT(decimal(38, 0), {x[2]}) AS e) AS {m})";
        }
        else
        {
            taken = $"SUBSTRING({text}, CONVERT(int, CASE WHEN {x[1]} < 1 THEN 1 WHEN {x[1]} > {PastLongestText} THEN {PastLongestText} ELSE {x[1]} END), {MaxSubstringLength})";
        }

        return $"CASE WHEN {nulls} THEN NULL WHEN {invalid} THEN {AqlUnsupportedValue.Raise(AqlUnsupportedValue.SubstringArgument, x[0])} ELSE {taken} END";
    });

    /// <summary>
    /// CONCAT joins its arguments; CONCAT_WS joins the second and later with the first between them. Either is NULL
    /// when any argument is, as SQL's <c>||</c> is: AQL does not say to skip absent values, so none is dropped silently.
    /// </summary>
    private string Concat(IReadOnlyList<string> arguments, bool separator)
    {
        if (!separator && arguments.Count == 1)
        {
            return arguments[0];
        }

        return Let(arguments, x =>
        {
            string Part(string column) => $"CONVERT(nvarchar(max), {column}) COLLATE {Bin2}";
            IEnumerable<string> parts = separator
                ? x.Skip(1).Select(Part).SelectMany((part, i) => i == 0 ? [part] : new[] { Part(x[0]), part })
                : x.Select(Part);
            return $"CASE WHEN {string.Join(" OR ", x.Select(column => column + " IS NULL"))} THEN NULL ELSE {string.Join(" + ", parts)} END";
        });
    }

    private static string OutOfRange(string number) =>
        $"CONVERT({NumberText}, {AqlUnsupportedValue.Raise(AqlUnsupportedValue.NumberRange, number)})";

    /// <summary>
    /// The decimal places of ROUND, known when the query compiles: an integer literal or an integral number
    /// parameter, 0 when omitted. A path or a fractional value is refused.
    /// </summary>
    private decimal RoundDigits(AqlFunctionCall call)
    {
        if (call.Arguments.Length == 1)
        {
            return 0;
        }

        decimal? digits = call.Arguments[1] switch
        {
            AqlIntegerLiteral integer => integer.Value,
            AqlParameter parameter when AqlScalar.FromParameter(parameter.Name, _arguments) is AqlScalar.NumberValue number
                && number.Value == decimal.Truncate(number.Value) => number.Value,
            _ => null,
        };
        return digits ?? throw new AqlNotSupportedException(
            $"ROUND digits must be an integer literal or an integer parameter, but {call.Arguments[1]} is not.");
    }

    /// <summary>
    /// Rounds half away from zero to <paramref name="digits"/> places. With 18 or more places every value in the
    /// domain is unchanged and with -21 or fewer it is 0; otherwise a value whose rounding reaches 1e20, which
    /// <c>decimal(38,18)</c> cannot hold, raises rather than overflowing.
    /// </summary>
    private string Round(string number, decimal digits)
    {
        if (digits >= 18)
        {
            return number;
        }

        if (digits <= -21)
        {
            return $"(CASE WHEN {number} IS NULL THEN NULL ELSE CONVERT({NumberText}, 0) END)";
        }

        int places = (int)digits;
        string threshold = AddParameter(n => new SqlParameter(n, SqlDbType.Decimal)
        {
            Precision = 38,
            Scale = 18,
            SqlValue = SqlDecimal.ConvertToPrecScale(RoundingLimit(places), 38, 18),
        });
        string scale = AddParameter(n => SqlParameters.Int(n, places));
        return Let([number], x =>
            $"CASE WHEN ABS({x[0]}) >= {threshold} THEN {OutOfRange(x[0])} ELSE ROUND({x[0]}, {scale}) END");
    }

    /// <summary>The smallest magnitude that rounds to 1e20 at <paramref name="places"/>: 1e20 - 5 x 10^(-places-1).</summary>
    private static SqlDecimal RoundingLimit(int places) =>
        places >= 0
            ? SqlDecimal.Parse(MaxIntegral + "." + new string('9', places) + "5")
            : new SqlDecimal(100_000_000_000_000_000_000m - (5m * Pow10(-places - 1)));

    private static decimal Pow10(int exponent)
    {
        decimal value = 1m;
        for (int i = 0; i < exponent; i++)
        {
            value *= 10m;
        }

        return value;
    }

    /// <summary>The compilation's clock reading in the AQL lexical form of <paramref name="function"/>.</summary>
    private string Clock(AqlFunction function) => _now.ToString(
        function switch
        {
            AqlFunction.CurrentDate => "yyyy-MM-dd",
            AqlFunction.CurrentTime => "HH:mm:ss",
            AqlFunction.CurrentTimezone => "zzz",
            _ => "yyyy-MM-dd'T'HH:mm:ss.fffzzz",
        },
        CultureInfo.InvariantCulture);
}
