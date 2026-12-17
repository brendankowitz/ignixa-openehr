// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Settings for writing a web template as JSON.</summary>
public sealed record WebTemplateJsonOptions
{
    /// <summary>Gets a value indicating whether the output is indented. Default <see langword="false"/>.</summary>
    public bool Indented { get; init; }

    /// <summary>Maximum size of the UTF-8 output in bytes. Default 64 MiB.</summary>
    public int MaxOutputBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 64 * 1024 * 1024;
}
