// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Resource limits for a single composition validation.</summary>
public sealed record TemplateValidationOptions
{
    /// <summary>Maximum number of alternative match attempts, including nested constraints. Default 100,000.</summary>
    public int MaxMatchAttempts
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 100_000;
}
