// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Resource limits and language settings for generating one web template.</summary>
public sealed record WebTemplateOptions
{
    /// <summary>The largest allowed <see cref="MaxDepth"/>. The JSON writer's nesting limit is derived from it.</summary>
    internal const int MaxDepthLimit = 256;

    /// <summary>
    /// Maximum nesting depth of the web template, counting collapsed levels and expanded internal references.
    /// Default 128; at most 256, so the serialized JSON (two JSON levels per tree level) stays within the writer's nesting limit.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or is above 256.</exception>
    public int MaxDepth
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxDepthLimit);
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
    /// Maximum work units: one per constraint object or attribute visited, ontology entry indexed, reference step, term lookup, name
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

    /// <summary>
    /// Maximum internal references one resolution follows, counting the reference and every reference its target path
    /// passes through or ends at. Default 32; at most 32, the most the template resolver itself follows, so a larger
    /// value would never be reached.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or is above 32.</exception>
    public int MaxReferenceHops
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, TemplateConstraintResolver.MaxHops);
            field = value;
        }
    } = TemplateConstraintResolver.MaxHops;

    /// <summary>Gets the source of openEHR terminology rubrics, or <see langword="null"/> to leave them out.</summary>
    public IOpenEhrTermRubrics? OpenEhrTermRubrics { get; init; }

    /// <summary>Gets the language to use when the template declares none, or <see langword="null"/> to derive one.</summary>
    /// <exception cref="ArgumentException">The value is empty or white space.</exception>
    public string? DefaultLanguage
    {
        get;
        init
        {
            if (value is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(value);
            }

            field = value;
        }
    }
}
