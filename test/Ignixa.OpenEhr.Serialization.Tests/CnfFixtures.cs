// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The vendored openEHR CNF canonical JSON fixtures (<c>vendor/openehr-cnf-compositions</c>). The inventory
/// comes from that source directory; the bytes are read from the copy beside the test assembly
/// (<c>cnf/</c>, made by the csproj), so a file the copy misses fails by name. Each member yields one theory
/// row per file, so a failure names the fixture. Rows are paths relative to the fixture root with forward slashes.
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

    private static readonly Lazy<string> SourceRoot = new(FindSourceRoot);

    public static TheoryData<string> Compositions => ToTheoryData(CompositionPaths());

    public static TheoryData<string> EhrStatuses => ToTheoryData(Matching("ehr/valid/", "query/data_load/ehrs/"));

    public static TheoryData<string> Contributions => ToTheoryData(ContributionPaths());

    public static TheoryData<string> InvalidWrongStructure => ToTheoryData(
        AllPaths().Where(path => path.EndsWith(InvalidWrongStructureSuffix, StringComparison.Ordinal)));

    public static TheoryData<string> InvalidRmPayloads => ToTheoryData(NotValidRmPayloads);

    /// <summary>
    /// Source fixtures under <c>vendor/openehr-cnf-compositions</c> that are neither positive nor a listed
    /// negative; empty unless the vendored set gains a file nobody wired up.
    /// </summary>
    public static IReadOnlyList<string> Uncovered() =>
        [.. AllPaths()
            .Except(CompositionPaths())
            .Except(Matching("ehr/valid/", "query/data_load/ehrs/"))
            .Except(ContributionPaths())
            .Except(NotValidRmPayloads)
            .Except(AllPaths().Where(path => path.EndsWith(InvalidWrongStructureSuffix, StringComparison.Ordinal)))];

    /// <summary>Source fixtures that are missing from the copied set the theories read; empty when the csproj glob copies them all.</summary>
    public static IReadOnlyList<string> NotCopied() => [.. AllPaths().Except(CopiedPaths())];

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

    private static IEnumerable<string> AllPaths() => Inventory(SourceRoot.Value);

    private static IEnumerable<string> CopiedPaths() => Inventory(Root);

    private static IEnumerable<string> Inventory(string directory) =>
        Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    private static string FindSourceRoot()
    {
        // The source directory, not the copied one: a fixture the csproj glob fails to copy must still be seen.
        var repoRoot = RepoRootFromBuild() ?? WalkUpToSolution();
        return Path.Combine(repoRoot, "vendor", "openehr-cnf-compositions");
    }

    /// <summary>The repository root the csproj recorded at build time; it survives output outside the repository (<c>--artifacts-path</c>).</summary>
    private static string? RepoRootFromBuild() =>
        typeof(CnfFixtures).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "RepoRoot")?.Value is { } root && File.Exists(Path.Combine(root, "All.slnx"))
            ? root
            : null;

    private static string WalkUpToSolution()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "All.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("All.slnx was not found in the RepoRoot assembly metadata or in any parent of " + AppContext.BaseDirectory);
    }

    private static TheoryData<string> ToTheoryData(IEnumerable<string> paths) => [.. paths];
}
