// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// A query literal or parameter value normalised to the four types the SQL executor compares: the value's type, not
/// the stored value's, decides how a comparison runs.
/// </summary>
internal abstract partial record AqlScalar
{
    private const int MaxDecimalScale = 18;
    private const decimal MaxMagnitude = 1e20m;

    /// <summary>A string compared exactly, code unit by code unit.</summary>
    public sealed record TextValue(string Value) : AqlScalar;

    /// <summary>A number compared as <c>decimal(38,18)</c>.</summary>
    public sealed record NumberValue(decimal Value) : AqlScalar;

    /// <summary>A boolean; only equality is defined.</summary>
    public sealed record BooleanValue(bool Value) : AqlScalar;

    /// <summary>An instant compared against stored date-times that carry an offset.</summary>
    public sealed record InstantValue(DateTimeOffset Value) : AqlScalar;

    /// <summary>Converts a literal; date-only, time-only and offset-less date-time literals are rejected.</summary>
    public static AqlScalar FromLiteral(AqlLiteral literal) => literal switch
    {
        AqlStringLiteral { Temporal: AqlTemporalKind.None } text => new TextValue(text.Value),
        AqlStringLiteral { Temporal: AqlTemporalKind.DateTime } text => Instant(text.Value, "literal " + text),
        AqlStringLiteral { Temporal: AqlTemporalKind.Date } text => throw new AqlNotSupportedException(
            AqlUnsupportedReason.Value,
            $"The date literal {text} is not supported: a date has no instant to compare; use a date-time with an offset."),
        AqlStringLiteral text => throw new AqlNotSupportedException(
            AqlUnsupportedReason.Value,
            $"The time literal {text} is not supported: a time of day has no instant to compare; use a date-time with an offset."),
        AqlIntegerLiteral integer => Number(integer.Value, "literal " + integer),
        AqlRealLiteral real => Number(real.Value, "literal " + real),
        AqlBooleanLiteral boolean => new BooleanValue(boolean.Value),
        AqlNullLiteral => throw new AqlNotSupportedException(
            AqlUnsupportedReason.Value,
            "NULL cannot be compared: comparisons are two-valued, so a comparison with NULL has no answer; use EXISTS or NOT EXISTS to test for absence."),
        _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The literal {literal} is not supported."),
    };

    /// <summary>Converts the caller's value of parameter <paramref name="name"/>.</summary>
    public static AqlScalar FromParameter(string name, IReadOnlyDictionary<string, object?> parameters)
    {
        if (!parameters.TryGetValue(name, out object? value))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The query uses parameter ${name}, which is missing from the parameters.");
        }

        string origin = "parameter $" + name;
        return value switch
        {
            null => throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The value of {origin} is null; null cannot be compared."),
            string text => new TextValue(text),
            bool boolean => new BooleanValue(boolean),
            Guid guid => new TextValue(guid.ToString("D", CultureInfo.InvariantCulture)),
            DateTimeOffset instant => new InstantValue(instant),
            DateTime { Kind: DateTimeKind.Utc } utc => new InstantValue(new DateTimeOffset(utc)),
            DateTime { Kind: DateTimeKind.Local } local => new InstantValue(new DateTimeOffset(local)),
            DateTime => throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The value of {origin} is a date-time without an offset; supply a DateTimeOffset or a UTC or local DateTime."),
            sbyte or byte or short or ushort or int or uint or long or ulong => Number(Convert.ToDecimal(value, CultureInfo.InvariantCulture), origin),
            decimal number => Number(number, origin),
            double number => FromLexeme(double.IsFinite(number), number.ToString("R", CultureInfo.InvariantCulture), origin),
            float number => FromLexeme(float.IsFinite(number), number.ToString("R", CultureInfo.InvariantCulture), origin),
            JsonElement json => FromJson(json, origin),
            _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The value of {origin} has the unsupported type {value.GetType().Name}."),
        };
    }

    // A binary floating-point value is compared as the shortest decimal that names it, which is what a caller wrote;
    // one that is not exactly that decimal (or has no decimal form in range) is refused rather than rounded.
    private static AqlScalar FromLexeme(bool isFinite, string lexeme, string origin) =>
        isFinite && AqlExactNumber.TryParse(lexeme, out decimal number)
            ? Number(number, origin)
            : throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The value of {origin} is not a finite number that can be compared exactly (at most 18 decimal places, below 1e20).");

    private static AqlScalar FromJson(JsonElement json, string origin) => json.ValueKind switch
    {
        JsonValueKind.String => new TextValue(json.GetString()!),
        JsonValueKind.True => new BooleanValue(true),
        JsonValueKind.False => new BooleanValue(false),
        JsonValueKind.Number => FromLexeme(isFinite: true, json.GetRawText(), origin),
        _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The value of {origin} is JSON of kind {json.ValueKind}, which cannot be compared."),
    };

    private static NumberValue Number(decimal value, string origin)
    {
        // Dividing by a decimal with many fractional zeros drops this value's own trailing zeros.
        decimal normalized = value / 1.0000000000000000000000000000m;
        int scale = (decimal.GetBits(normalized)[3] >> 16) & 0xFF;
        if (scale > MaxDecimalScale || Math.Abs(normalized) >= MaxMagnitude)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Value,
                $"The number from {origin} needs more than {MaxDecimalScale} decimal places or is not below 1e20, which SQL comparison cannot hold exactly.");
        }

        return new NumberValue(normalized);
    }

    private static InstantValue Instant(string text, string origin)
    {
        if (!OffsetSuffix().IsMatch(text))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The date-time {origin} has no offset; add Z or an offset such as +01:00 so it names an instant.");
        }

        if (SubTickPrecision().IsMatch(text))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Value, "The date-time literal exceeds SQL's fractional-second precision; use an instant representable in 100-nanosecond ticks.");
        }

        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset instant))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The date-time {origin} is not a valid ISO 8601 instant.");
        }

        return new InstantValue(instant);
    }

    [GeneratedRegex(@"(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex OffsetSuffix();

    [GeneratedRegex(@"\.[0-9]{7}0*[1-9]")]
    private static partial Regex SubTickPrecision();
}
