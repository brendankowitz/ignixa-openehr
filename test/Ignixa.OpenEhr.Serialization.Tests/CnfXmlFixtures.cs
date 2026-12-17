// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The XML files of the vendored CNF Robot test data (<c>vendor/openehr-cnf-robot/robot/_resources/test_data_sets</c>). The
/// inventory comes from that source directory; the bytes are read from the copy beside the test assembly (<c>cnf-xml/</c>,
/// made by the csproj), so a file the copy misses fails by name. Every file is positive canonical XML, a listed malformed
/// negative, or explicitly excluded. Rows are paths relative to the test data root with forward slashes.
/// </summary>
internal static class CnfXmlFixtures
{
    private const string InvalidWrongStructureSuffix = "__invalid_wrong_structure.xml";

    /// <summary>
    /// Template Data Documents (TDD): XML in a template-specific namespace (<c>http://schemas.oceanehr.com/templates</c>) for
    /// the Robot suite's TDD endpoint, not openEHR canonical XML, so they are not read here at all.
    /// </summary>
    private const string TemplateDataDocuments = "compositions/TDD/";

    private static readonly string[] CanonicalXmlDirectories = ["compositions/CANONICAL_XML/", "compositions/valid/", "xml_compositions/"];

    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "cnf-xml");

    private static readonly string SourceRoot = Path.Combine(RepoPaths.Root, "vendor", "openehr-cnf-robot", "robot", "_resources", "test_data_sets");

    /// <summary>
    /// Canonical XML compositions (namespace v1). <c>nested.en.v1__invalid_opt_doesnt_exist.xml</c> is among them: it is
    /// structurally valid and only references a template that does not exist, which reading does not check.
    /// </summary>
    public static TheoryData<string> Compositions => [.. CompositionPaths()];

    /// <summary>Canonical XML fixtures with the opening <c>&lt;</c> of their declaration removed: not well-formed.</summary>
    public static TheoryData<string> Malformed => [.. MalformedPaths()];

    /// <summary>Source files that are neither positive, malformed nor excluded; empty unless the vendored set gains an unwired file.</summary>
    public static IReadOnlyList<string> Uncovered() =>
        [.. AllPaths().Except(CompositionPaths()).Except(MalformedPaths()).Except(ExcludedPaths())];

    /// <summary>Source files that are missing from the copied set the theories read.</summary>
    public static IReadOnlyList<string> NotCopied() => [.. AllPaths().Except(Inventory(Root))];

    /// <summary>The excluded Template Data Documents; the inventory test checks the exclusion is not empty or stale.</summary>
    public static IReadOnlyList<string> Excluded() => [.. ExcludedPaths()];

    public static byte[] ReadBytes(string path) => File.ReadAllBytes(Path.Combine(Root, path));

    private static IEnumerable<string> CompositionPaths() =>
        AllPaths().Where(path => CanonicalXmlDirectories.Any(directory => IsDirectChildOf(path, directory)) && !path.EndsWith(InvalidWrongStructureSuffix, StringComparison.Ordinal));

    private static IEnumerable<string> MalformedPaths() =>
        AllPaths().Where(path => CanonicalXmlDirectories.Any(directory => IsDirectChildOf(path, directory)) && path.EndsWith(InvalidWrongStructureSuffix, StringComparison.Ordinal));

    private static IEnumerable<string> ExcludedPaths() => AllPaths().Where(path => IsDirectChildOf(path, TemplateDataDocuments));

    private static bool IsDirectChildOf(string path, string directory) =>
        path.StartsWith(directory, StringComparison.Ordinal) && !path.AsSpan(directory.Length).Contains('/');

    private static IEnumerable<string> AllPaths() => Inventory(SourceRoot);

    private static IEnumerable<string> Inventory(string directory) =>
        Directory.EnumerateFiles(directory, "*.xml", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);
}
