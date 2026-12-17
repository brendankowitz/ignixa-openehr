// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Resource limits and language settings for generating one web template.</summary>
public sealed record WebTemplateOptions
{
    /// <summary>Maximum nesting depth of the web template, counting collapsed levels and expanded internal references. Default 128.</summary>
    public int MaxDepth
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 128;

    /// <summary>Maximum nodes created, counting collapsed and synthetic nodes and every input list item. Default 100,000.</summary>
    public int MaxNodes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 100_000;

    /// <summary>
    /// Maximum work units: one per constraint object or attribute visited, reference step, term lookup, name
    /// alternative, sibling id assignment and binding, charged before the work. Default 2,000,000.
    /// </summary>
    public int MaxWorkUnits
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 2_000_000;

    /// <summary>Maximum UTF-16 code units of generated text (ids, names, localized maps, paths, labels). Default 32 Mi.</summary>
    public long MaxTextCharacters
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 32L * 1024 * 1024;

    /// <summary>Maximum internal references followed in a row. Default 32.</summary>
    public int MaxReferenceHops
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 32;

    /// <summary>Gets the source of openEHR terminology rubrics, or <see langword="null"/> to leave them out.</summary>
    public IOpenEhrTermRubrics? OpenEhrTermRubrics { get; init; }

    /// <summary>Gets the language to use when the template declares none, or <see langword="null"/> to derive one.</summary>
    public string? DefaultLanguage { get; init; }
}
