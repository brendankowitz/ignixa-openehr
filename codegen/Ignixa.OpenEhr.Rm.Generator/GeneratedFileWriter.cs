// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Rm.Generator;

/// <summary>
/// Writes generator output into a folder so that one run leaves exactly the generated path set:
/// existing files and folders whose path differs from a generated one only by letter case are
/// renamed to the generated spelling, files are rewritten only when their bytes change, <c>*.cs</c>
/// files the generator no longer produces are deleted, then empty subfolders are removed.
/// </summary>
/// <remarks>
/// Symbolic links and junctions are never followed or deleted through, so cleanup cannot reach
/// outside the output folder.
/// </remarks>
public static class GeneratedFileWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly EnumerationOptions TopLevel = new() { AttributesToSkip = FileAttributes.ReparsePoint };

    private static readonly EnumerationOptions Recursive = new() { AttributesToSkip = FileAttributes.ReparsePoint, RecurseSubdirectories = true };

    private static readonly EnumerationOptions AnyEntry = new() { AttributesToSkip = 0 };

    /// <param name="outputDirectory">The folder to write into; created when missing.</param>
    /// <param name="files">Contents keyed by path relative to <paramref name="outputDirectory"/>, with forward slashes.</param>
    public static GeneratedFileWriteResult Write(string outputDirectory, IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(outputDirectory);
        ReconcileCasing(outputDirectory, string.Empty, ExpectedPathsByFoldedCase(files.Keys));

        int written = 0, unchanged = 0, deleted = 0;
        foreach (var (relativePath, content) in files)
        {
            var path = Path.Combine(outputDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var bytes = Utf8NoBom.GetBytes(content);
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                unchanged++;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            written++;
        }

        foreach (var path in Directory.EnumerateFiles(outputDirectory, "*.cs", Recursive).ToList())
        {
            if (!files.ContainsKey(RelativePath(outputDirectory, path)))
            {
                File.Delete(path);
                deleted++;
            }
        }

        var emptyDirectories = Directory
            .EnumerateDirectories(outputDirectory, "*", Recursive)
            .OrderByDescending(d => d.Length)
            .Where(d => !Directory.EnumerateFileSystemEntries(d, "*", AnyEntry).Any())
            .ToList();
        foreach (var directory in emptyDirectories)
        {
            Directory.Delete(directory);
        }

        return new GeneratedFileWriteResult(written, unchanged, deleted);
    }

    /// <summary>Every generated file and folder path, keyed case-insensitively, mapped to its exact spelling.</summary>
    private static Dictionary<string, string> ExpectedPathsByFoldedCase(IEnumerable<string> files)
    {
        var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            Add(file);
            for (var separator = file.LastIndexOf('/'); separator > 0; separator = file.LastIndexOf('/', separator - 1))
            {
                Add(file[..separator]);
            }
        }

        return expected;

        void Add(string path)
        {
            if (!expected.TryAdd(path, path) && expected[path] != path)
            {
                throw new InvalidOperationException($"Generated paths {expected[path]} and {path} differ only by case.");
            }
        }
    }

    private static void ReconcileCasing(string directory, string relativeDirectory, Dictionary<string, string> expected)
    {
        var directoryNames = Directory.EnumerateDirectories(directory, "*", TopLevel).Select(Path.GetFileName).OfType<string>().ToList();
        var fileNames = Directory.EnumerateFiles(directory, "*", TopLevel).Select(Path.GetFileName).OfType<string>().ToList();
        var siblings = directoryNames.Concat(fileNames).ToHashSet(StringComparer.Ordinal);

        foreach (var fileName in fileNames)
        {
            CorrectCase(directory, relativeDirectory, fileName, siblings, expected, File.Move);
        }

        foreach (var directoryName in directoryNames)
        {
            var corrected = CorrectCase(directory, relativeDirectory, directoryName, siblings, expected, Directory.Move);
            ReconcileCasing(Path.Combine(directory, corrected), Combine(relativeDirectory, corrected), expected);
        }
    }

    /// <summary>
    /// Renames an entry to the generated spelling when they differ only by case. When the exact
    /// spelling also exists (a case-sensitive file system), the entry is left for the stale pass.
    /// </summary>
    private static string CorrectCase(
        string directory,
        string relativeDirectory,
        string name,
        HashSet<string> siblings,
        Dictionary<string, string> expected,
        Action<string, string> move)
    {
        var relative = Combine(relativeDirectory, name);
        if (!expected.TryGetValue(relative, out var target) || target == relative)
        {
            return name;
        }

        var targetName = target[(target.LastIndexOf('/') + 1)..];
        if (siblings.Contains(targetName))
        {
            return name;
        }

        // A case-only rename goes through a temporary name; case-insensitive file systems treat the
        // direct rename as a no-op or an error.
        var temporary = Path.Combine(directory, targetName + "." + Guid.NewGuid().ToString("N"));
        move(Path.Combine(directory, name), temporary);
        move(temporary, Path.Combine(directory, targetName));
        return targetName;
    }

    private static string Combine(string relativeDirectory, string name) =>
        relativeDirectory.Length == 0 ? name : relativeDirectory + "/" + name;

    private static string RelativePath(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
