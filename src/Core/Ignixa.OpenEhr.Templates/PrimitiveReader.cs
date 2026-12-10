// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Reads <c>C_PRIMITIVE</c> items and the interval types. ISO 8601 values (range bounds and assumed
/// values) are checked against the lexical patterns of the ITS-XML <c>BaseTypes.xsd</c>; constraint
/// patterns such as <c>yyyy-mm-??</c> are kept as written.
/// </summary>
internal static partial class PrimitiveReader
{
    private static readonly OptShape IntervalShape =
        new(["lower_included", "upper_included", "lower_unbounded", "upper_unbounded", "lower", "upper"]);

    private static readonly OptShape StringShape = new(["pattern", "list_open", "assumed_value"], repeated: ["list"]);

    private static readonly OptShape NumberShape = new(["range", "assumed_value"], repeated: ["list"]);

    private static readonly OptShape BooleanShape = new(["true_valid", "false_valid", "assumed_value"]);

    private static readonly OptShape TemporalShape = new(["pattern", "timezone_validity", "range", "assumed_value"]);

    private static readonly OptShape DurationShape = new(["pattern", "range", "assumed_value"]);

    /// <summary>Gets the names of the primitive constraint types this reader supports.</summary>
    public static IReadOnlySet<string> TypeNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "C_STRING", "C_INTEGER", "C_REAL", "C_BOOLEAN", "C_DATE", "C_DATE_TIME", "C_TIME", "C_DURATION",
    };

    /// <summary>Reads a primitive item whose resolved <c>xsi:type</c> is one of <see cref="TypeNames"/>.</summary>
    public static CPrimitive Read(XElement item, string type)
    {
        var constraint = ReadItem(item, type);
        TemporalConstraint.PrepareRange(constraint);
        TemporalConstraint.PreparePattern(constraint);
        if (constraint is CString { Pattern: not null } text)
        {
            ConstraintValue.GetStringMatcher(text);
        }

        return constraint;
    }

    private static CPrimitive ReadItem(XElement item, string type) => type switch
    {
        "C_STRING" => ReadString(new OptElement(item, StringShape)),
        "C_INTEGER" => ReadInteger(new OptElement(item, NumberShape)),
        "C_REAL" => ReadReal(new OptElement(item, NumberShape)),
        "C_BOOLEAN" => ReadBoolean(new OptElement(item, BooleanShape)),
        "C_DATE" => ReadTemporal(new OptElement(item, TemporalShape), IsoKind.Date, (p, z, r, a) => new CDate(p, z, r, a)),
        "C_DATE_TIME" => ReadTemporal(new OptElement(item, TemporalShape), IsoKind.DateTime, (p, z, r, a) => new CDateTime(p, z, r, a)),
        "C_TIME" => ReadTemporal(new OptElement(item, TemporalShape), IsoKind.Time, (p, z, r, a) => new CTime(p, z, r, a)),
        "C_DURATION" => ReadDuration(new OptElement(item, DurationShape)),
        _ => throw OptElement.Error(item, $"unsupported primitive constraint type '{type}'"),
    };

    /// <summary>Reads an interval whose bounds are converted by <paramref name="bound"/>.</summary>
    public static Interval<T> ReadInterval<T>(XElement element, Func<XElement, T> bound)
        where T : struct
    {
        var interval = new OptElement(element, IntervalShape);
        var (lowerFlag, upperFlag) = (Included(interval, "lower"), Included(interval, "upper"));
        var (lower, lowerIncluded) = Side<T?>(interval, "lower", lowerFlag, e => bound(e));
        var (upper, upperIncluded) = Side<T?>(interval, "upper", upperFlag, e => bound(e));
        return new Interval<T>(lower, lowerIncluded, upper, upperIncluded);
    }

    private static Iso8601Interval ReadIsoInterval(XElement element, IsoKind kind)
    {
        var interval = new OptElement(element, IntervalShape);
        var (lowerFlag, upperFlag) = (Included(interval, "lower"), Included(interval, "upper"));
        var (lower, lowerIncluded) = Side(interval, "lower", lowerFlag, e => (string?)Iso(e, kind));
        var (upper, upperIncluded) = Side(interval, "upper", upperFlag, e => (string?)Iso(e, kind));
        return new Iso8601Interval(lower, lowerIncluded, upper, upperIncluded);
    }

    // Lexed before either side is normalized, so a malformed flag is an error even on an unbounded side.
    // An absent flag means included.
    private static bool Included(OptElement interval, string side) =>
        interval.Optional($"{side}_included") is not { } flag || OptElement.ToBoolean(flag);

    /// <summary>
    /// Reads one side of an interval: the bound is present exactly when the side is bounded, and an
    /// unbounded side is never included, whatever its lexed <paramref name="included"/> flag says.
    /// <typeparamref name="T"/> is nullable so that an unbounded side reads as <see langword="null"/>.
    /// </summary>
    private static (T? Bound, bool Included) Side<T>(OptElement interval, string side, bool included, Func<XElement, T> bound)
    {
        var unbounded = OptElement.ToBoolean(interval.Required($"{side}_unbounded"));
        var value = interval.Optional(side);
        if (unbounded)
        {
            return value is null
                ? (default, false)
                : throw OptElement.Error(value, $"'{side}' must be absent when '{side}_unbounded' is true");
        }

        return (bound(value ?? interval.Required(side)), included);
    }

    private static CString ReadString(OptElement item) => new(
        item.OptionalText("pattern"),
        new IndexedList<string>(item.Many("list").Select(OptElement.Text)),
        item.Optional("list_open") is { } open ? OptElement.ToBoolean(open) : null,
        item.OptionalText("assumed_value"));

    private static CInteger ReadInteger(OptElement item) => new(
        new IndexedList<int>(item.Many("list").Select(OptElement.ToInt32), Comparer<int>.Default),
        item.Optional("range") is { } range ? ReadInterval(range, OptElement.ToInt32) : null,
        item.Optional("assumed_value") is { } assumed ? OptElement.ToInt32(assumed) : null);

    private static CReal ReadReal(OptElement item) => new(
        new IndexedList<double>(item.Many("list").Select(OptElement.ToDouble), Comparer<double>.Default),
        item.Optional("range") is { } range ? ReadInterval(range, OptElement.ToDouble) : null,
        item.Optional("assumed_value") is { } assumed ? OptElement.ToDouble(assumed) : null);

    private static CBoolean ReadBoolean(OptElement item) => new(
        OptElement.ToBoolean(item.Required("true_valid")),
        OptElement.ToBoolean(item.Required("false_valid")),
        item.Optional("assumed_value") is { } assumed ? OptElement.ToBoolean(assumed) : null);

    private static T ReadTemporal<T>(
        OptElement item,
        IsoKind kind,
        Func<string?, TimezoneValidity?, Iso8601Interval?, string?, T> create)
        where T : CTemporal => create(
            item.OptionalText("pattern"),
            item.Optional("timezone_validity") is { } validity ? Validity(validity) : null,
            item.Optional("range") is { } range ? ReadIsoInterval(range, kind) : null,
            item.Optional("assumed_value") is { } assumed ? Iso(assumed, kind) : null);

    private static CDuration ReadDuration(OptElement item) => new(
        item.OptionalText("pattern"),
        item.Optional("range") is { } range ? ReadIsoInterval(range, IsoKind.Duration) : null,
        item.Optional("assumed_value") is { } assumed ? Iso(assumed, IsoKind.Duration) : null);

    private static TimezoneValidity Validity(XElement element) => OptElement.Text(element).Trim() switch
    {
        "mandatory" => TimezoneValidity.Mandatory,
        "optional" => TimezoneValidity.Optional,
        "prohibited" => TimezoneValidity.Prohibited,
        var other => throw OptElement.Error(element, $"invalid timezone validity '{other}' in '{OptElement.Name(element)}'"),
    };

    private static string Iso(XElement element, IsoKind kind)
    {
        var text = OptElement.Text(element).Trim();
        var pattern = kind switch
        {
            IsoKind.Date => DatePattern(),
            IsoKind.DateTime => DateTimePattern(),
            IsoKind.Time => TimePattern(),
            _ => DurationPattern(),
        };

        return pattern.IsMatch(text)
            ? text
            : throw OptElement.Error(element, $"invalid ISO 8601 {kind.ToString()} '{text}' in '{OptElement.Name(element)}'");
    }

    [GeneratedRegex(@"^[0-9]{4}((0[1-9]|1[0-2])(0[1-9]|[12][0-9]|3[01])?|-(0[1-9]|1[0-2])(-(0[1-9]|[12][0-9]|3[01]))?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    [GeneratedRegex(
        @"^([01][0-9]|2[0-3])([0-5][0-9]((?:[0-5][0-9]|60)([,.][0-9]+)?)?)?(Z|([+\-](0[0-9]|1[0-4])(00|30|45)?))?$" +
        @"|^([01][0-9]|2[0-3])(:[0-5][0-9](:(?:[0-5][0-9]|60)([,.][0-9]+)?)?)?(Z|([+\-](0[0-9]|1[0-4])(:(00|30|45))?))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    [GeneratedRegex(
        @"^[0-9]{4}((0[1-9]|1[0-2])((0[1-9]|[12][0-9]|3[01])(T([01][0-9]|2[0-3])([0-5][0-9]((?:[0-5][0-9]|60)([,.][0-9]+)?)?)?(Z|([+\-](0[0-9]|1[0-4])(00|30|45)?))?)?)?)?$" +
        @"|^[0-9]{4}(-(0[1-9]|1[0-2])(-(0[1-9]|[12][0-9]|3[01])(T([01][0-9]|2[0-3])(:[0-5][0-9](:(?:[0-5][0-9]|60)([,.][0-9]+)?)?)?(Z|([+\-](0[0-9]|1[0-4])(:(00|30|45))?))?)?)?)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateTimePattern();

    [GeneratedRegex(@"^P([0-9]+Y)?([0-9]+M)?([0-9]+W)?([0-9]+D)?(T([0-9]+H)?([0-9]+M)?([0-9]+(\.[0-9]+)?S)?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex DurationPattern();

    private enum IsoKind
    {
        Date,
        DateTime,
        Time,
        Duration,
    }
}
