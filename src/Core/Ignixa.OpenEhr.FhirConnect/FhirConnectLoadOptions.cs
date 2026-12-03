// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// Resource limits applied to every FHIR Connect file before and while its YAML is read, so a
/// hostile or accidental file cannot exhaust memory or time. A file that exceeds a limit is rejected
/// with a <see cref="FhirConnectIssueCodes.YamlLimit"/> issue.
/// </summary>
public sealed record FhirConnectLoadOptions
{
    /// <summary>The largest accepted <see cref="MaxDepth"/>.</summary>
    public const int MaxDepthCap = 1_000;

    /// <summary>Maximum UTF-8 size of a file, checked before parsing. Default 1 MiB.</summary>
    public int MaxFileBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 1_048_576;

    /// <summary>
    /// Maximum nesting of YAML mappings and sequences (the root mapping is depth 1). Default 64, at most
    /// <see cref="MaxDepthCap"/>: validation and typing recurse over the nesting, so the cap keeps a
    /// hostile file from exhausting the stack.
    /// </summary>
    public int MaxDepth
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxDepthCap);
            field = value;
        }
    } = 64;

    /// <summary>Maximum number of YAML nodes (keys, scalars, mappings and sequences). Default 100,000.</summary>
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
    /// Maximum number of <c>*.yml</c>/<c>*.yaml</c> files <see cref="FhirConnectRepository.LoadDirectory"/> loads from one
    /// directory tree. Default 10,000. Over the limit, nothing is loaded and one fatal issue is returned.
    /// </summary>
    public int MaxFiles
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 10_000;
}
