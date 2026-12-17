// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Converts template intervals into web template ranges; an interval unbounded on both sides is no range.</summary>
internal static class WebTemplateIntervals
{
    public static WebTemplateInterval? Real(Interval<double>? interval) =>
        interval is null || (interval.Lower is null && interval.Upper is null)
            ? null
            : new WebTemplateInterval(
                interval.Lower is { } lower ? WebTemplateScalar.FromDecimal(lower) : null,
                interval.LowerIncluded,
                interval.Upper is { } upper ? WebTemplateScalar.FromDecimal(upper) : null,
                interval.UpperIncluded);

    public static WebTemplateInterval? Integer(Interval<int>? interval) =>
        interval is null || (interval.Lower is null && interval.Upper is null)
            ? null
            : new WebTemplateInterval(
                interval.Lower is { } lower ? WebTemplateScalar.FromInteger(lower) : null,
                interval.LowerIncluded,
                interval.Upper is { } upper ? WebTemplateScalar.FromInteger(upper) : null,
                interval.UpperIncluded);

    /// <summary>An integer range with exclusive bounds moved inward by one, so both bounds are inclusive.</summary>
    public static WebTemplateInterval? InclusiveInteger(Interval<int>? interval) =>
        interval is null || (interval.Lower is null && interval.Upper is null)
            ? null
            : new WebTemplateInterval(
                interval.Lower is { } lower ? WebTemplateScalar.FromInteger(interval.LowerIncluded ? lower : lower + 1L) : null,
                true,
                interval.Upper is { } upper ? WebTemplateScalar.FromInteger(interval.UpperIncluded ? upper : upper - 1L) : null,
                true);

    /// <summary>A range with the ISO 8601 bounds kept as written, charged as generated text.</summary>
    public static WebTemplateInterval? Text(Iso8601Interval? interval, WebTemplateGenerationContext context, string path) =>
        interval is null || (interval.Lower is null && interval.Upper is null)
            ? null
            : new WebTemplateInterval(
                interval.Lower is { } lower ? WebTemplateScalar.FromText(context.ChargeText(lower, path)) : null,
                interval.LowerIncluded,
                interval.Upper is { } upper ? WebTemplateScalar.FromText(context.ChargeText(upper, path)) : null,
                interval.UpperIncluded);

    /// <summary>A range that admits exactly <paramref name="value"/>.</summary>
    public static WebTemplateInterval Fixed(double value) =>
        new(WebTemplateScalar.FromDecimal(value), true, WebTemplateScalar.FromDecimal(value), true);

    /// <summary>A validation of the given parts, or <see langword="null"/> when there is none.</summary>
    public static WebTemplateValidation? Validation(WebTemplateInterval? range, WebTemplateInterval? precision = null, string? pattern = null) =>
        range is null && precision is null && string.IsNullOrEmpty(pattern) ? null : new WebTemplateValidation(range, precision, pattern);
}
