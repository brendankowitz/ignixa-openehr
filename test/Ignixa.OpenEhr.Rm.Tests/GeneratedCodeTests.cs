// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm.Generator;

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// Regeneration guard: the committed <c>*.cs</c> files under <c>Generated/</c> must be exactly what
/// the generator produces from the vendored BMM, so nobody hand-edits generated code or forgets to regenerate.
/// </summary>
public class GeneratedCodeTests
{
    private const string RegenerateCommand = "dotnet run --project codegen/Ignixa.OpenEhr.Rm.Generator";

    [Fact]
    public void GivenVendoredBmm_WhenGeneratorRuns_ThenOutputMatchesCommittedGeneratedFolder()
    {
        IReadOnlyDictionary<string, string> expected = RmCodeGenerator.Generate(RepoPaths.BmmDirectory);
        Dictionary<string, byte[]> actual = ReadGeneratedFolder();

        var missing = expected.Keys.Where(path => !actual.ContainsKey(path)).Order(StringComparer.Ordinal).ToList();
        var extra = actual.Keys.Where(path => !expected.ContainsKey(path)).Order(StringComparer.Ordinal).ToList();
        var differing = expected
            .Where(file => actual.TryGetValue(file.Key, out var bytes) && !bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(file.Value)))
            .Select(file => file.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

        var problems = new List<string>();
        problems.AddRange(missing.Select(path => $"missing: {path}"));
        problems.AddRange(extra.Select(path => $"extra: {path}"));
        problems.AddRange(differing.Select(path => $"differs: {path}"));

        problems.ShouldBeEmpty(
            $"src/Core/Ignixa.OpenEhr.Rm/Generated is out of date with the generator. Rerun `{RegenerateCommand}` and commit the result. Files:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
        expected.Count.ShouldBeGreaterThan(0);
    }

    /// <summary>
    /// The committed <c>*.cs</c> files (extension matched case-insensitively, so a stray <c>Foo.CS</c>
    /// counts), keyed by exact-case relative path. Other files, such as <c>.gitattributes</c>, are not
    /// generator output and are ignored, as the generator itself ignores them.
    /// </summary>
    private static Dictionary<string, byte[]> ReadGeneratedFolder()
    {
        var root = RepoPaths.GeneratedDirectory;
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                File.ReadAllBytes,
                StringComparer.Ordinal);
    }
}
