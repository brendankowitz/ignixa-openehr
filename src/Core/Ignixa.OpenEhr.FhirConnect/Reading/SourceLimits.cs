// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The hard ceilings of reading one FHIR source (design §3), per conversion call; they are not repository load limits.
/// Each is charged before the work it bounds, and the first value past it is refused with one positioned, value-free
/// issue. Sizes follow the Bundle writer's conventions: UTF-8 bytes as System.Text.Json's default writer emits them,
/// and nesting counted in JSON containers.
/// </summary>
internal static class SourceLimits
{
    /// <summary>The most UTF-8 bytes the source may have as written compactly (the largest vendored lab Bundle is 48,184).</summary>
    public const int MaxSourceBytes = 4 * 1024 * 1024;

    /// <summary>The most raw UTF-8 bytes the reader may scan or pass to the DOM parser, including formatting.</summary>
    public const int MaxRawBytes = 2 * MaxSourceBytes;

    /// <summary>The deepest nesting of JSON objects and arrays, the source's own root object included (the writer's 64).</summary>
    public const int MaxDepth = 64;

    /// <summary>The most JSON values admission visits: the root, every member value and every array item.</summary>
    public const int MaxNodes = 65_536;

    /// <summary>The most resources besides the root: entries of every Bundle, contained and embedded resources.</summary>
    public const int MaxResources = 1_024;

    /// <summary>The most resources one resource may contain.</summary>
    public const int MaxContained = 256;

    /// <summary>The most reference resolutions a call may attempt, misses and repeats included.</summary>
    public const int MaxDereferences = 4_096;

    /// <summary>The most references a traversal may be inside at once (the active hops of a <see cref="ReferenceTrail"/>).</summary>
    public const int MaxReferenceHops = 32;

    /// <summary>The most matches one read may select.</summary>
    public const int MaxMatches = 1_024;

    /// <summary>
    /// The most dropped schema positions admission retains (see <see cref="SourceRejections"/>). Past it any subject may
    /// be among the positions not retained, so one subject cannot be established and the source is refused.
    /// </summary>
    public const int MaxRejectedPositions = 1_024;

    /// <summary>
    /// The FHIRPath work of a call: every evaluated expression node costs one step plus one per result, and every request
    /// the evaluator makes for an element's children one step plus one per child. A string operand costs one more
    /// step per additional started KiB of UTF-16 on every access (see <see cref="SourceNode"/>).
    /// </summary>
    public const int MaxWork = 250_000;

    /// <summary>The longest mapping FHIRPath read, in characters.</summary>
    public const int MaxExpressionLength = 4_096;

    /// <summary>The most expression nodes, and the deepest parenthesis nesting, of a mapping FHIRPath read.</summary>
    public const int MaxExpressionNodes = 64;
    // Derived tier-0 estimate: 260 KiB for flat input plus 18 KiB per level, or about 368 KiB. See the README.
    public const int MaxExpressionNesting = 6;

    /// <summary>
    /// The most issues one read lists. Two slots are reserved: the summary saying that more were found, and the first
    /// limit failure found once the others are full.
    /// </summary>
    public const int MaxIssues = 256;
}
