// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>A range with an optional lower and upper bound, each inclusive or exclusive.</summary>
public sealed record WebTemplateInterval
{
    internal WebTemplateInterval(WebTemplateScalar? min, bool minInclusive, WebTemplateScalar? max, bool maxInclusive)
    {
        if (min is null && max is null)
        {
            throw new ArgumentException("An interval needs at least one bound.", nameof(min));
        }

        Min = min;
        MinInclusive = min is not null && minInclusive;
        Max = max;
        MaxInclusive = max is not null && maxInclusive;
    }

    /// <summary>Gets the lower bound, or <see langword="null"/> when the range is unbounded below.</summary>
    public WebTemplateScalar? Min { get; }

    /// <summary>Gets a value indicating whether <see cref="Min"/> itself is allowed. <see langword="false"/> without a lower bound.</summary>
    public bool MinInclusive { get; }

    /// <summary>Gets the upper bound, or <see langword="null"/> when the range is unbounded above.</summary>
    public WebTemplateScalar? Max { get; }

    /// <summary>Gets a value indicating whether <see cref="Max"/> itself is allowed. <see langword="false"/> without an upper bound.</summary>
    public bool MaxInclusive { get; }
}
