// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// The committed CNF composition inventory <c>Composition/cnf-manifest.json</c> (design section 8, gates 1 and 2): every
/// non-negative candidate with its OPT pinned by path and SHA-256, the refusals with their causes, and the negatives.
/// Paths are relative to the vendor folders the manifest names; <see cref="OutputPath"/> maps a source to its copy in the
/// test output directory.
/// </summary>
internal sealed record CnfManifest(
    string Vendor,
    string Templates,
    IReadOnlyList<CnfRoot> Roots,
    IReadOnlyList<CnfCandidate> Candidates,
    IReadOnlyList<CnfNegative> Negatives)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private static readonly Lazy<CnfManifest> Committed = new(() =>
        JsonSerializer.Deserialize<CnfManifest>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Composition", "cnf-manifest.json")), SerializerOptions)
        ?? throw new FormatException("The CNF manifest is empty."));

    [JsonPropertyName("$comment")]
    public string Comment { get; init; } = string.Empty;

    public static CnfManifest Load() => Committed.Value;

    /// <summary>
    /// The copy of a composition source in the test output directory, relative to it (see the test project's links):
    /// <c>compositions/…</c> stays, <c>data_load/compositions/x</c> is <c>data_load/x</c> and
    /// <c>query/data_load/compositions/x</c> is <c>query/x</c>, all under <c>cnf-compositions/</c>.
    /// </summary>
    public static string OutputPath(string source) => "cnf-compositions/" + OutputName(source);

    /// <summary>The name the round-trip theories use for a source: its output path without <c>cnf-compositions/</c>.</summary>
    public static string OutputName(string source) => source switch
    {
        _ when source.StartsWith("query/data_load/compositions/", StringComparison.Ordinal) => "query/" + source["query/data_load/compositions/".Length..],
        _ when source.StartsWith("data_load/compositions/", StringComparison.Ordinal) => "data_load/" + source["data_load/compositions/".Length..],
        _ when source.StartsWith("compositions/", StringComparison.Ordinal) => source,
        _ => throw new ArgumentException($"'{source}' is under no candidate root.", nameof(source)),
    };

    /// <summary>The repository root: the nearest ancestor of the test output directory that holds <c>All.slnx</c>.</summary>
    public static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "All.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("No ancestor of the test output directory holds All.slnx; the vendor source tree cannot be reconciled.");
    }
}
