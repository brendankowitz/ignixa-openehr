// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
    /// alternative, sibling id assignment, unique-id candidate tried and binding, charged before the work; generating,
    /// hashing or building an id also pays one unit per whole KiB of it. Default 2,000,000.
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

    /// <summary>Gets the source of openEHR terminology rubrics, or <see langword="null"/> to leave them out.</summary>
    public IOpenEhrTermRubrics? OpenEhrTermRubrics { get; init; }

    /// <summary>
    /// Maximum elapsed time of one generation, measured on <see cref="WorkClock"/> from its start, before the ontologies
    /// are indexed (<c>work-limit</c>). A safety net behind the deterministic limits, not a timer: it is polled when work
    /// is charged (the first charge and every 64th charge: calls 1, 64, 128, …), inside large batches and before success, and never
    /// interrupts running work. Default 30 seconds (<see cref="SdtFormatOptions.DefaultMaxElapsedTime"/>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive (including <see cref="Timeout.InfiniteTimeSpan"/>).</exception>
    public TimeSpan MaxElapsedTime
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            field = value;
        }
    } = SdtFormatOptions.DefaultMaxElapsedTime;

    /// <summary>Gets the monotonic clock <see cref="MaxElapsedTime"/> is measured on. Default <see cref="TimeProvider.System"/>.</summary>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public TimeProvider WorkClock
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = TimeProvider.System;

    /// <summary>
    /// Gets the token of the generation, observed on every charge; when it is canceled generation throws
    /// <see cref="OperationCanceledException"/> carrying it, never a refusal. Default <see cref="CancellationToken.None"/>.
    /// </summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>Gets the language to use when the template declares none, or <see langword="null"/> to derive one.</summary>
    /// <exception cref="ArgumentException">The value is empty or white space.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The value is longer than an identifier may be (256 UTF-16 code units, the OPT parser's limit for a language).
    /// </exception>
    public string? DefaultLanguage
    {
        get;
        init
        {
            if (value is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(value);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, Templates.ConstraintReader.MaxIdentifierLength, nameof(value));
            }

            field = value;
        }
    }
}
