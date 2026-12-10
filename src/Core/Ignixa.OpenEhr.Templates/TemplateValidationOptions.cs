// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Resource limits for a single composition validation.</summary>
public sealed record TemplateValidationOptions
{
    /// <summary>Maximum work units shared by alternative matching and occurrence assignment. Default 100,000.</summary>
    public int MaxWorkUnits
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 100_000;
}
