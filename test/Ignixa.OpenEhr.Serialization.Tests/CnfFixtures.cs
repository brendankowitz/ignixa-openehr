// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The vendored openEHR CNF canonical JSON fixtures (<c>vendor/openehr-cnf-compositions</c>), copied to
/// <c>cnf/</c> beside the test assembly. Each member yields one theory row per file, so a failure names the
/// fixture. Rows are paths relative to <c>cnf/</c> with forward slashes.
/// </summary>
internal static class CnfFixtures
{
    private const string InvalidWrongStructureSuffix = "__invalid_wrong_structure.json";

    /// <summary>
    /// Upstream fixtures that are not valid RM payloads, so they are negative fixtures rather than golden ones.
    /// <c>creation_modification</c> sets both <c>versions[i].data</c> to a whole CONTRIBUTION payload (itself
    /// holding ORIGINAL_VERSIONs where an RM CONTRIBUTION holds OBJECT_REFs); see
    /// <c>vendor/openehr-cnf-compositions/SOURCE.md</c>. The reader rejects it, correctly.
    /// </summary>
    private static readonly string[] NotValidRmPayloads =
    [
        "contributions/valid/minimal/minimal_admin.contribution.creation_modification.json",
    ];

    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "cnf");

    public static TheoryData<string> Compositions => ToTheoryData(CompositionPaths());

    public static TheoryData<string> EhrStatuses => ToTheoryData(Matching("ehr/valid/", "query/data_load/ehrs/"));

    public static TheoryData<string> Contributions => ToTheoryData(ContributionPaths());

    public static TheoryData<string> InvalidWrongStructure => ToTheoryData(
        AllPaths().Where(path => path.EndsWith(InvalidWrongStructureSuffix, StringComparison.Ordinal)));

    public static TheoryData<string> InvalidRmPayloads => ToTheoryData(NotValidRmPayloads);

    /// <summary>Fixtures that are neither positive nor a listed negative; empty unless the vendored set gains a file nobody wired up.</summary>
    public static IReadOnlyList<string> Uncovered() =>
        [.. AllPaths()
            .Except(CompositionPaths())
            .Except(Matching("ehr/valid/", "query/data_load/ehrs/"))
            .Except(ContributionPaths())
            .Except(NotValidRmPayloads)
            .Except(AllPaths().Where(path => path.EndsWith(InvalidWrongStructureSuffix, StringComparison.Ordinal)))];

    public static byte[] ReadBytes(string path) => File.ReadAllBytes(Path.Combine(Root, path));

    private static IEnumerable<string> ContributionPaths() =>
        Matching("contributions/valid/").Except(NotValidRmPayloads);

    private static IEnumerable<string> CompositionPaths() =>
        AllPaths()
            .Where(path => IsDirectChildOf(path, "compositions/CANONICAL_JSON/")
                || path.StartsWith("compositions/valid/", StringComparison.Ordinal)
                || path.StartsWith("data_load/compositions/", StringComparison.Ordinal)
                || path.StartsWith("query/data_load/compositions/", StringComparison.Ordinal))
            .Where(path => !path.EndsWith(InvalidWrongStructureSuffix, StringComparison.Ordinal));

    private static IEnumerable<string> Matching(params string[] prefixes) =>
        AllPaths().Where(path => prefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)));

    private static bool IsDirectChildOf(string path, string directory) =>
        path.StartsWith(directory, StringComparison.Ordinal) && !path.AsSpan(directory.Length).Contains('/');

    private static IEnumerable<string> AllPaths() =>
        Directory.EnumerateFiles(Root, "*.json", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    private static TheoryData<string> ToTheoryData(IEnumerable<string> paths) => [.. paths];
}
