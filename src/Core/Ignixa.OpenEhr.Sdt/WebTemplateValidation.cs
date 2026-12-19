// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The constraints on an input value: an allowed range, a precision and a pattern.</summary>
public sealed record WebTemplateValidation
{
    internal WebTemplateValidation(WebTemplateInterval? range = null, WebTemplateInterval? precision = null, string? pattern = null)
    {
        if (range is null && precision is null && string.IsNullOrEmpty(pattern))
        {
            throw new ArgumentException("A validation needs a range, a precision or a pattern.", nameof(range));
        }

        Range = range;
        Precision = precision;
        Pattern = string.IsNullOrEmpty(pattern) ? null : pattern;
    }

    /// <summary>Gets the allowed range of the value, or <see langword="null"/>.</summary>
    public WebTemplateInterval? Range { get; }

    /// <summary>Gets the allowed number of decimal places, or <see langword="null"/>.</summary>
    public WebTemplateInterval? Precision { get; }

    /// <summary>Gets the pattern the value must match, or <see langword="null"/>.</summary>
    public string? Pattern { get; }
}
