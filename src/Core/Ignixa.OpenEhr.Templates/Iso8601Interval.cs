// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// An interval over ISO 8601 dates, date-times, times or durations. Bounds keep their original
/// lexical form (openEHR allows partial precision), checked only for lexical shape when parsed.
/// A <see langword="null"/> bound is unbounded; an inclusion flag is <see langword="true"/> only for a
/// bound that is present and included.
/// </summary>
/// <param name="Lower">The lower bound, or <see langword="null"/> when unbounded.</param>
/// <param name="LowerIncluded">Whether <paramref name="Lower"/> is part of the interval.</param>
/// <param name="Upper">The upper bound, or <see langword="null"/> when unbounded.</param>
/// <param name="UpperIncluded">Whether <paramref name="Upper"/> is part of the interval.</param>
public sealed record Iso8601Interval(string? Lower, bool LowerIncluded, string? Upper, bool UpperIncluded);
